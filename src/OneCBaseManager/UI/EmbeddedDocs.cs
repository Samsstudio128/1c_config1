using System.Reflection;
using System.Text;

namespace OneCBaseManager.UI;

/// <summary>
/// Встроенная инструкция. Файл docs/GUIDE.md копируется в сборку как встроенный ресурс,
/// поэтому «Инструкция» работает даже когда рядом с EXE лежит только он один
/// (пользователи часто скачивают один файл из релиза).
/// </summary>
internal static class EmbeddedDocs
{
    private const string ResourceName = "OneCBaseManager.Инструкция.md";

    private static string? cached;

    /// <summary>Текст инструкции из ресурса. null — ресурс недоступен.</summary>
    public static string? Text
    {
        get
        {
            if (cached is not null)
            {
                return cached;
            }

            try
            {
                var assembly = Assembly.GetExecutingAssembly();
                using var stream = assembly.GetManifestResourceStream(ResourceName);
                if (stream is null)
                {
                    return null;
                }

                using var reader = new StreamReader(stream, Encoding.UTF8);
                cached = reader.ReadToEnd();
                return cached;
            }
            catch
            {
                // Инструкция не критична для работы программы.
                return null;
            }
        }
    }
}
