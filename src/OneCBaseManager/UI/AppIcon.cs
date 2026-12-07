using System.Drawing;
using System.Reflection;

namespace OneCBaseManager.UI;

/// <summary>Иконка приложения (из exe-ресурса, с запасным вариантом).</summary>
internal static class AppIcon
{
    private static Icon? cached;

    public static Icon Value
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
                var stream = assembly.GetManifestResourceStream("app.ico");
                if (stream is not null)
                {
                    cached = new Icon(stream);
                    return cached;
                }

                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                {
                    cached = Icon.ExtractAssociatedIcon(exe);
                    if (cached is not null)
                    {
                        return cached;
                    }
                }
            }
            catch
            {
                // не критично
            }

            cached = SystemIcons.Application;
            return cached;
        }
    }
}
