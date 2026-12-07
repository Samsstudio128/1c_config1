using OneCBaseManager.Config;
using Xunit;

namespace OneCBaseManager.Tests;

public class OneCStartConfigTests
{
    [Fact]
    public void NewFile_SavedAsUtf16LeWithBom()
    {
        var fs = new FakeFileSystem();
        var path = @"C:\ProgramData\1C\1CEStart\1CEStart.cfg";
        var cfg = OneCStartConfigFile.Load(fs, path);
        cfg.AddValue("CommonInfoBases", @"C:\ProgramData\1CBaseManager\1c-lists\1CBaseManager.v8i");
        cfg.Save(fs);

        var bytes = fs.ReadAllBytes(path);
        Assert.Equal(0xFF, bytes[0]);
        Assert.Equal(0xFE, bytes[1]);
        Assert.Contains("CommonInfoBases=", fs.ReadText(path));
    }

    [Fact]
    public void AddValue_IsIdempotent_AndCaseInsensitiveForPaths()
    {
        var fs = new FakeFileSystem();
        var path = @"C:\ProgramData\1C\1CEStart\1CEStart.cfg";
        var cfg = OneCStartConfigFile.Load(fs, path);
        Assert.True(cfg.AddValue("CommonInfoBases", @"C:\Lists\Bases.v8i"));
        Assert.False(cfg.AddValue("CommonInfoBases", @"c:\lists\bases.V8I"));
        Assert.Single(cfg.GetValues("CommonInfoBases"));
    }

    [Fact]
    public void ExistingUtf16File_PreservedOtherParameters()
    {
        var fs = new FakeFileSystem();
        var path = @"C:\ProgramData\1C\1CEStart\1CEStart.cfg";
        var original = "InstalledLocation=C:\\Program Files\\1cv8\r\nDefaultVersion=8.3-8.3.27.1786\r\n";
        fs.WriteAllBytes(path, TextFileFormat.Encode(original, TextEncodingKind.Utf16Le));

        var cfg = OneCStartConfigFile.Load(fs, path);
        cfg.AddValue("CommonInfoBases", @"C:\Lists\bases.v8i");
        cfg.Save(fs);

        var text = fs.ReadText(path);
        Assert.Contains("InstalledLocation=C:\\Program Files\\1cv8", text);
        Assert.Contains("DefaultVersion=8.3-8.3.27.1786", text);
        Assert.Contains("CommonInfoBases=C:\\Lists\\bases.v8i", text);
        Assert.Equal(0xFF, fs.ReadAllBytes(path)[0]);
    }

    [Fact]
    public void RemoveValuesUnder_RemovesOnlyOurLists()
    {
        var fs = new FakeFileSystem();
        var path = @"C:\ProgramData\1C\1CEStart\1CEStart.cfg";
        var original = "CommonInfoBases=\\\\srv\\1c\\other.v8i\r\nCommonInfoBases=C:\\ProgramData\\1CBaseManager\\1c-lists\\old.v8i\r\n";
        fs.WriteAllBytes(path, TextFileFormat.Encode(original, TextEncodingKind.Utf16Le));

        var cfg = OneCStartConfigFile.Load(fs, path);
        var removed = cfg.RemoveValuesUnder("CommonInfoBases", @"C:\ProgramData\1CBaseManager\1c-lists");

        Assert.Equal(1, removed);
        Assert.Contains("\\\\srv\\1c\\other.v8i", cfg.Serialize());
        Assert.DoesNotContain("old.v8i", cfg.Serialize());
    }

    [Fact]
    public void MultipleCommonInfoBases_AllValuesRead()
    {
        var fs = new FakeFileSystem();
        var path = @"C:\ProgramData\1C\1CEStart\1CEStart.cfg";
        var original = "CommonInfoBases=\\\\srv01\\1c-lists\\cluster.v8i\r\nCommonInfoBases=\\\\srv01\\1c-lists\\manual.v8i\r\n";
        fs.WriteAllBytes(path, TextFileFormat.Encode(original, TextEncodingKind.Utf16Le));

        var cfg = OneCStartConfigFile.Load(fs, path);
        Assert.Equal(2, cfg.GetValues("CommonInfoBases").Count);
    }
}

public class TextFileFormatTests
{
    [Fact]
    public void Encode_Utf16Le_HasBomAndCrlf()
    {
        var bytes = TextFileFormat.Encode("a=1\nb=2\n", TextEncodingKind.Utf16Le);
        Assert.Equal(0xFF, bytes[0]);
        Assert.Equal(0xFE, bytes[1]);
        Assert.Equal("a=1\r\nb=2\r\n", TextFileFormat.Decode(bytes, TextEncodingKind.Utf16Le));
    }

    [Fact]
    public void Detect_Utf8WithoutBom()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("Connect=File=\"C:\\buh\";");
        Assert.Equal(TextEncodingKind.Utf8NoBom, TextFileFormat.Detect(bytes, out _));
    }

    [Fact]
    public void Detect_AnsiCyrylic()
    {
        TestEnvironment.Init();
        var bytes = System.Text.Encoding.GetEncoding(1251).GetBytes("[Бухгалтерия]");
        Assert.Equal(TextEncodingKind.Ansi, TextFileFormat.Detect(bytes, out _));
    }
}
