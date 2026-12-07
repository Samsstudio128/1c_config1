using System.Text;

namespace OneCBaseManager.Config;

/// <summary>Кодировка текстового файла 1С.</summary>
public enum TextEncodingKind
{
    Utf8NoBom,
    Utf8Bom,
    Utf16Le,
    Utf16Be,
    Ansi,
}

/// <summary>
/// Чтение и запись текстовых файлов 1С с автоопределением кодировки.
/// Программа запуска 1С (1CEStart.cfg) требует UTF-16LE, файлы списков .v8i — UTF-8.
/// </summary>
public static class TextFileFormat
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);
    private static readonly UTF8Encoding Utf8Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    static TextFileFormat()
    {
        // Нужно для чтения старых файлов в кодировке Windows-1251.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>Определяет кодировку файла по BOM; без BOM сначала пробует строгий UTF-8.</summary>
    public static TextEncodingKind Detect(byte[] bytes, out Encoding encoding)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            encoding = Utf8NoBom;
            return TextEncodingKind.Utf8Bom;
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            encoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: false);
            return TextEncodingKind.Utf16Le;
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            encoding = new UnicodeEncoding(bigEndian: true, byteOrderMark: false);
            return TextEncodingKind.Utf16Be;
        }

        try
        {
            Utf8Strict.GetString(bytes);
            encoding = Utf8NoBom;
            return TextEncodingKind.Utf8NoBom;
        }
        catch (DecoderFallbackException)
        {
            encoding = Encoding.GetEncoding(1251);
            return TextEncodingKind.Ansi;
        }
    }

    public static string ReadText(byte[] bytes)
    {
        var kind = Detect(bytes, out _);
        return Decode(bytes, kind);
    }

    public static string Decode(byte[] bytes, TextEncodingKind kind)
    {
        var offset = kind switch
        {
            TextEncodingKind.Utf8Bom => 3,
            TextEncodingKind.Utf16Le or TextEncodingKind.Utf16Be => 2,
            _ => 0,
        };

        if (offset > bytes.Length)
        {
            offset = 0;
        }

        var encoding = kind switch
        {
            TextEncodingKind.Utf16Le => new UnicodeEncoding(bigEndian: false, byteOrderMark: false),
            TextEncodingKind.Utf16Be => new UnicodeEncoding(bigEndian: true, byteOrderMark: false),
            TextEncodingKind.Ansi => Encoding.GetEncoding(1251),
            _ => Utf8NoBom,
        };

        var text = encoding.GetString(bytes, offset, bytes.Length - offset);
        return text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
    }

    /// <summary>Кодирует текст в указанной кодировке. Переводы строк приводятся к CRLF.</summary>
    public static byte[] Encode(string text, TextEncodingKind kind)
    {
        var normalized = NormalizeNewLines(text).Replace("\n", "\r\n", StringComparison.Ordinal);

        return kind switch
        {
            TextEncodingKind.Utf16Le => Concat(new byte[] { 0xFF, 0xFE }, new UnicodeEncoding(bigEndian: false, byteOrderMark: false).GetBytes(normalized)),
            TextEncodingKind.Utf16Be => Concat(new byte[] { 0xFE, 0xFF }, new UnicodeEncoding(bigEndian: true, byteOrderMark: false).GetBytes(normalized)),
            TextEncodingKind.Utf8Bom => Concat(new byte[] { 0xEF, 0xBB, 0xBF }, Utf8NoBom.GetBytes(normalized)),
            TextEncodingKind.Ansi => Encoding.GetEncoding(1251).GetBytes(normalized),
            _ => Utf8NoBom.GetBytes(normalized),
        };
    }

    public static string NormalizeNewLines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static byte[] Concat(byte[] first, byte[] second)
    {
        var result = new byte[first.Length + second.Length];
        Buffer.BlockCopy(first, 0, result, 0, first.Length);
        Buffer.BlockCopy(second, 0, result, first.Length, second.Length);
        return result;
    }
}
