using System.Security.Cryptography;

namespace OneCBaseManager.Services;

/// <summary>Итог скачивания обновления.</summary>
/// <param name="ExePath">Путь к скачанному exe (имя с версией, например «1CBaseManager-1.4.3.exe»).</param>
/// <param name="Hash">SHA256 скачанного файла в hex.</param>
/// <param name="Trusted">Совпал ли хеш с официальным файлом контрольной суммы.</param>
public sealed record DownloadResult(string ExePath, string Hash, bool Trusted);

/// <summary>
/// Скачивание EXE обновления и его подготовка к запуску.
///
/// Почему «рядом с программой»: Windows не даёт перезаписать запущенный exe (файл занят),
/// поэтому рядом кладётся файл с версией в имени, и после выхода программы его копируют
/// на место старого. Скачивание идёт через <see cref="IFileSystem"/>, поэтому логика
/// проверяется на Linux-агенте без Windows.
/// </summary>
public sealed class UpdateDownloader
{
    private readonly IFileSystem fileSystem;
    private readonly Func<Uri, CancellationToken, Task<byte[]?>> fetchBytes;
    private readonly Func<Uri, CancellationToken, Task<string?>> fetchText;

    public UpdateDownloader(
        IFileSystem? fileSystem = null,
        Func<Uri, CancellationToken, Task<byte[]?>>? fetchBytes = null,
        Func<Uri, CancellationToken, Task<string?>>? fetchText = null)
    {
        this.fileSystem = fileSystem ?? RealFileSystem.Instance;
        this.fetchBytes = fetchBytes ?? UpdateDownloader.defaultFetchBytes;
        this.fetchText = fetchText ?? UpdateDownloader.defaultFetchText;
    }

    /// <summary>
    /// Скачивает нужный файл рядом с программой и сверяет SHA256 с официальным.
    /// Хеш не совпал — файл всё равно остаётся (пользователь решает), но Trusted=false.
    /// </summary>
    public async Task<DownloadResult> DownloadAsync(
        UpdateInfo info,
        bool is64Bit,
        string targetDirectory,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var url = info.AssetUrlFor(is64Bit);
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new InvalidOperationException(
                $"В релизе {info.SemanticVersion} нет файла программы для этой разрядности.");
        }

        var bytes = await fetchBytes(new Uri(url!), cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("Не удалось скачать файл обновления.");

        if (bytes.Length < 1024)
        {
            // Ответ вида HTML-страницы ошибки вместо файла: не подменяем программу мусором.
            throw new InvalidOperationException("Скачанный файл слишком мал — похоже, это не программа.");
        }

        progress?.Report(0.9);

        fileSystem.CreateDirectory(targetDirectory);
        // PathUtil.Combine, а не Path.Combine: тесты идут на Linux, где Path.Combine
        // склеил бы «C:\App» и имя через прямой слэш и путь перестал быть Windows-путём.
        var exePath = PathUtil.Combine(targetDirectory, $"1CBaseManager-{info.SemanticVersion}.exe");
        fileSystem.WriteAllBytes(exePath, bytes);

        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var trusted = false;

        // Контрольная сумма своей разрядности: хеш x64-файла не подходит для x86.
        var checksumUrl = info.ChecksumUrlFor(is64Bit);
        if (!string.IsNullOrWhiteSpace(checksumUrl))
        {
            try
            {
                var text = await fetchText(new Uri(checksumUrl!), cancellationToken).ConfigureAwait(false);
                var expected = parseSha256(text);
                trusted = expected is not null && expected.Equals(hash, StringComparison.OrdinalIgnoreCase);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Без файла контрольной суммы обновление всё равно доступно — доверия просто меньше.
                trusted = false;
            }
        }

        progress?.Report(1.0);
        return new DownloadResult(exePath, hash, trusted);
    }

    /// <summary>Извлекает первый SHA256 из файла контрольной суммы (формат «хеш  имя»).</summary>
    public static string? parseSha256(string? checksumText)
    {
        if (string.IsNullOrWhiteSpace(checksumText))
        {
            return null;
        }

        // PowerShell (Out-File -Encoding utf8 в версии 5.1) пишет файл с BOM, а Trim() его
        // не убирает: токен получался длиной 65 и проверка на 64 символа всегда проваливалась.
        foreach (var line in checksumText.TrimStart('\uFEFF').Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var token = line.Trim().TrimStart('\uFEFF').Split(' ', '\t')[0].Trim();
            if (token.Length == 64 && token.All(static c => Uri.IsHexDigit(c)))
            {
                return token.ToUpperInvariant();
            }
        }

        return null;
    }

    /// <summary>
    /// Подменяет текущий exe скачанным. Вызывать ТОЛЬКО после выхода программы:
    /// запущенный файл занят и перезаписать его нельзя.
    /// </summary>
    public bool TryApply(string downloadedExe, string currentExe)
    {
        try
        {
            fileSystem.CopyFile(downloadedExe, currentExe, overwrite: true);
            return true;
        }
        catch
        {
            // Нет прав (программа лежит в Program Files) или файл всё ещё занят.
            return false;
        }
    }

    /// <summary>Скачанный файл остался после успешной замены — убираем, чтобы не копился мусор.</summary>
    public void DeleteDownloaded(string downloadedExe)
    {
        try
        {
            if (fileSystem.FileExists(downloadedExe))
            {
                fileSystem.DeleteFile(downloadedExe);
            }
        }
        catch
        {
            // Не критично: файл удалит пользователь.
        }
    }

    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromMinutes(10) };

    private static async Task<byte[]?> defaultFetchBytes(Uri uri, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("1CBaseManager/" + AppVersion.Semantic);

        using var response = await HttpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        // Файл ~66 МБ: читаем целиком, но только после проверки, что это не HTML-заглушка.
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not null && mediaType.Contains("text/html", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string?> defaultFetchText(Uri uri, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("1CBaseManager/" + AppVersion.Semantic);

        using var response = await HttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }
}
