using OneCBaseManager.Config;
using OneCBaseManager.Models;
using OneCBaseManager.Services;
using Xunit;

namespace OneCBaseManager.Tests;

public class IBaseImportTests
{
    private const string SampleV8i = """
        [Бухгалтерия]
        Connect=Srvr="srv-1c";Ref="buh";
        ID=11111111-1111-1111-1111-111111111111

        [Файловая]
        Connect=File="C:\1C\bases\buh";
        ID=22222222-2222-2222-2222-222222222222

        [Плохая запись]
        Connect=Srvr="";
        ID=33333333-3333-3333-3333-333333333333
        """;

    [Fact]
    public void Import_AddsValidBasesFromV8i()
    {
        var doc = V8iDocument.Parse(SampleV8i);
        var result = IBaseImportService.ImportFromDocument(doc, Array.Empty<InfoBaseEntry>());

        Assert.Equal(2, result.Added.Count);
        Assert.Single(result.SkippedInvalid);
        Assert.Contains(result.Added, e => e.Name == "Бухгалтерия" && e.Mode == ConnectionMode.Server);
        Assert.Contains(result.Added, e => e.Name == "Файловая" && e.Mode == ConnectionMode.File);
    }

    [Fact]
    public void Import_SkipsExistingByConnect()
    {
        var doc = V8iDocument.Parse(SampleV8i);
        var existing = new[]
        {
            new InfoBaseEntry { Name = "Другое имя", Mode = ConnectionMode.Server, Server = "srv-1c", ServerBaseName = "buh" },
        };

        var result = IBaseImportService.ImportFromDocument(doc, existing);

        Assert.Single(result.Added);
        Assert.Equal("Файловая", result.Added[0].Name);
        Assert.Contains("Бухгалтерия", result.SkippedDuplicates);
    }

    [Fact]
    public void Import_DetectsDuplicatesInsideFile()
    {
        const string text = """
            [База]
            Connect=Srvr="srv";Ref="buh";

            [База-копия]
            Connect=Srvr="srv";Ref="buh";
            """;

        var result = IBaseImportService.ImportFromDocument(V8iDocument.Parse(text), Array.Empty<InfoBaseEntry>());

        Assert.Single(result.Added);
        Assert.Single(result.SkippedDuplicates);
    }

    [Fact]
    public void Import_FromFileSystem_ReadsUtf8Bom()
    {
        var fs = new FakeFileSystem();
        var path = @"C:\lists\shared.v8i";
        fs.WriteAllBytes(path, TextFileFormat.Encode(SampleV8i, TextEncodingKind.Utf8Bom));

        var result = IBaseImportService.ImportFromFile(fs, path, Array.Empty<InfoBaseEntry>());

        Assert.Equal(2, result.Added.Count);
    }

    [Fact]
    public void Import_MissingFile_ReportsError()
    {
        var fs = new FakeFileSystem();
        var result = IBaseImportService.ImportFromFile(fs, @"C:\nope.v8i", Array.Empty<InfoBaseEntry>());

        Assert.Empty(result.Added);
        Assert.Single(result.SkippedInvalid);
    }

    [Fact]
    public void Import_KeepsFolderAndExtraKeys()
    {
        const string text = """
            [Отчётность]
            Connect=Srvr="srv";Ref="rep";
            Folder=/Сервис
            OrderInList=1
            """;

        var result = IBaseImportService.ImportFromDocument(V8iDocument.Parse(text), Array.Empty<InfoBaseEntry>());
        var entry = Assert.Single(result.Added);

        Assert.Equal("/Сервис", entry.Folder);
        Assert.Equal("1", entry.Extra["OrderInList"]);
    }
}

public class V8iEmptyConnectTests
{
    [Fact]
    public void EmptySrvrValue_IsRejectedByValidation()
    {
        var doc = V8iDocument.Parse("""
            [Пустая]
            Connect=Srvr="";Ref="";
            ID=33333333-3333-3333-3333-333333333333
            """);

        var entry = Assert.Single(doc.Entries);
        Assert.Equal(OneCBaseManager.Models.ConnectionMode.Server, entry.Mode);
        Assert.NotEmpty(entry.Validate());
    }

    [Fact]
    public void EmptyFileValue_IsRejectedByValidation()
    {
        var doc = V8iDocument.Parse("""
            [Пустая]
            Connect=File="";
            """);

        var entry = Assert.Single(doc.Entries);
        Assert.Equal(OneCBaseManager.Models.ConnectionMode.File, entry.Mode);
        Assert.NotEmpty(entry.Validate());
    }

    [Fact]
    public void UnsupportedConnect_StaysOther()
    {
        var doc = V8iDocument.Parse("""
            [Веб]
            Connect=ws=http://server/base
            """);

        var entry = Assert.Single(doc.Entries);
        Assert.Equal(OneCBaseManager.Models.ConnectionMode.Other, entry.Mode);
    }
}

public class V8iPartialConnectTests
{
    [Fact]
    public void SrvrWithoutRef_IsServerModeAndInvalid()
    {
        var entry = Assert.Single(V8iDocument.Parse("""
            [Только сервер]
            Connect=Srvr="srv-1c";
            """).Entries);

        Assert.Equal(OneCBaseManager.Models.ConnectionMode.Server, entry.Mode);
        Assert.Equal("srv-1c", entry.Server);
        Assert.NotEmpty(entry.Validate());
    }

    [Fact]
    public void RefWithoutSrvr_IsServerModeAndInvalid()
    {
        var entry = Assert.Single(V8iDocument.Parse("""
            [Только Ref]
            Connect=Ref="buh";
            """).Entries);

        Assert.Equal(OneCBaseManager.Models.ConnectionMode.Server, entry.Mode);
        Assert.Equal("buh", entry.ServerBaseName);
        Assert.NotEmpty(entry.Validate());
    }
}

public class AppVersionTests
{
    [Theory]
    [InlineData("1.0.0", "1.0.0")]
    [InlineData("1.0.0+42", "1.0.0")]
    [InlineData("2.13.7+2025.12.07", "2.13.7")]
    [InlineData("v3.4.5", "3.4.5")]
    [InlineData("10.5.2", "10.5.2")]
    [InlineData("1CBaseManager 1.0.0", "1.0.0")]
    [InlineData("1CBaseManager 1.0.0+42", "1.0.0")]
    [InlineData("", "0.0.0")]
    [InlineData(null, "0.0.0")]
    [InlineData("неизвестно", "0.0.0")]
    public void ToSemantic_ExtractsMajorMinorPatch(string? raw, string expected)
    {
        Assert.Equal(expected, OneCBaseManager.AppVersion.ToSemantic(raw));
    }

    [Fact]
    public void CliLine_IsParseable()
    {
        var line = OneCBaseManager.AppVersion.CliLine;
        Assert.Matches(@"^1CBaseManager \d+\.\d+\.\d+$", line);
    }
}
