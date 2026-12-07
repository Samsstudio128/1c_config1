using System.Net;
using System.Net.Sockets;
using OneCBaseManager.Models;
using OneCBaseManager.Services;

namespace OneCBaseManager.Services;

/// <summary>Результат проверки одной базы.</summary>
public sealed record BaseCheckResult(string Name, bool Ok, string Message);

/// <summary>
/// Проверка доступности баз:
/// файловая — существует ли каталог и файл 1Cv8.1CD;
/// серверная — резолвится ли имя сервера и открыт ли порт (1540 по умолчанию).
/// </summary>
public static class ConnectionTester
{
    public const int DefaultClusterPort = 1540;

    public static async Task<BaseCheckResult> CheckAsync(InfoBaseEntry entry, int timeoutMs = 1500)
    {
        try
        {
            return entry.Mode switch
            {
                ConnectionMode.File => CheckFile(entry),
                ConnectionMode.Server => await CheckServerAsync(entry, timeoutMs).ConfigureAwait(false),
                _ => new BaseCheckResult(entry.Name, false, "Проверка для этого типа подключения не поддерживается"),
            };
        }
        catch (Exception ex)
        {
            return new BaseCheckResult(entry.Name, false, ex.Message);
        }
    }

    private static BaseCheckResult CheckFile(InfoBaseEntry entry)
    {
        var path = entry.FilePath;
        if (!Directory.Exists(path))
        {
            return new BaseCheckResult(entry.Name, false, $"Каталог не найден: {path}");
        }

        var databaseFile = Path.Combine(path, "1Cv8.1CD");
        if (File.Exists(databaseFile))
        {
            return new BaseCheckResult(entry.Name, true, $"Файл базы найден: {databaseFile}");
        }

        return new BaseCheckResult(entry.Name, false, $"В каталоге нет файла 1Cv8.1CD: {path}");
    }

    private static async Task<BaseCheckResult> CheckServerAsync(InfoBaseEntry entry, int timeoutMs)
    {
        var (host, port) = ParseServer(entry.Server);
        if (string.IsNullOrWhiteSpace(host))
        {
            return new BaseCheckResult(entry.Name, false, "Не указан сервер");
        }

        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(host, new CancellationTokenSource(timeoutMs * 2).Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return new BaseCheckResult(entry.Name, false, $"Сервер «{host}» не найден в сети (DNS)");
        }

        var lastError = string.Empty;
        foreach (var address in addresses.Take(3))
        {
            using var client = new TcpClient();
            try
            {
                using var cts = new CancellationTokenSource(timeoutMs);
                await client.ConnectAsync(address, port, cts.Token).ConfigureAwait(false);
                return new BaseCheckResult(entry.Name, true, $"Сервер доступен: {host}:{port} ({address}), база Ref=\"{entry.ServerBaseName}\"");
            }
            catch (OperationCanceledException)
            {
                lastError = $"Нет ответа от {host}:{port} за {timeoutMs} мс";
            }
            catch (SocketException ex)
            {
                lastError = $"Порт {port} недоступен на {host}: {ex.SocketErrorCode}";
            }
        }

        return new BaseCheckResult(entry.Name, false, lastError);
    }

    private static (string Host, int Port) ParseServer(string server)
    {
        var value = (server ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return (string.Empty, DefaultClusterPort);
        }

        var index = value.LastIndexOf(':');
        if (index > 0 && int.TryParse(value[(index + 1)..], out var port) && port is > 0 and <= 65535)
        {
            return (value[..index], port);
        }

        return (value, DefaultClusterPort);
    }
}
