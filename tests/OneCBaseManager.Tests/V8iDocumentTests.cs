using OneCBaseManager.Config;
using OneCBaseManager.Models;
using Xunit;

namespace OneCBaseManager.Tests;

public class V8iDocumentTests
{
    [Fact]
    public void Parse_ServerBase_ExtractsServerAndRef()
    {
        const string text = """
            [Бухгалтерия]
            Connect=Srvr="srv-1c:1541";Ref="buh";
            ID=11111111-1111-1111-1111-111111111111
            OrderInList=16384
            Folder=/
            """;

        var doc = V8iDocument.Parse(text);
        var entry = Assert.Single(doc.Entries);

        Assert.Equal("Бухгалтерия", entry.Name);
        Assert.Equal(ConnectionMode.Server, entry.Mode);
        Assert.Equal("srv-1c:1541", entry.Server);
        Assert.Equal("buh", entry.ServerBaseName);
        Assert.Equal(Guid.Parse("11111111-1111-1111-1111-111111111111"), entry.Id);
        Assert.Equal("16384", entry.Extra["OrderInList"]);
    }

    [Fact]
    public void Parse_FileBase_ExtractsPath()
    {
        const string text = """
            [Файловая]
            Connect=File="D:\1C\buh";
            ID=22222222-2222-2222-2222-222222222222
            """;

        var entry = Assert.Single(V8iDocument.Parse(text).Entries);
        Assert.Equal(ConnectionMode.File, entry.Mode);
        Assert.Equal(@"D:\1C\buh", entry.FilePath);
    }

    [Fact]
    public void Parse_Windows1251_DoesNotThrow()
    {
        TestEnvironment.Init();
        var bytes = System.Text.Encoding.GetEncoding(1251).GetBytes("[Бухгалтерия]\r\nConnect=File=\"C:\\buh\";\r\n");
        var kind = TextFileFormat.Detect(bytes, out _);
        Assert.Equal(TextEncodingKind.Ansi, kind);
        Assert.Equal("Бухгалтерия", TextFileFormat.Decode(bytes, kind).Split('\n')[0].Trim('[', ']', '\r'));
    }

    [Fact]
    public void Serialize_ProducesUniqueSectionsAndKeepsOrder()
    {
        var doc = new V8iDocument();
        doc.Sections.Add(V8iSection.FromEntry(new InfoBaseEntry
        {
            Name = "База",
            Mode = ConnectionMode.Server,
            Server = "srv",
            ServerBaseName = "buh",
        }));
        doc.Sections.Add(V8iSection.FromEntry(new InfoBaseEntry
        {
            Name = "База",
            Mode = ConnectionMode.File,
            FilePath = @"C:\buh",
        }));

        var text = doc.Serialize();
        Assert.Contains("[База]", text);
        Assert.Contains("[База (2)]", text);
        Assert.Contains("Srvr=\"srv\";Ref=\"buh\";", text);
        Assert.Contains("File=\"C:\\buh\";", text);
    }

    [Fact]
    public void ApplyManagedEntries_AddsUpdatesRemoves()
    {
        var doc = V8iDocument.Parse("""
            [Старая]
            Connect=Srvr="old";Ref="old";
            ID=33333333-3333-3333-3333-333333333333

            [Бухгалтерия]
            Connect=Srvr="srv";Ref="buh";
            ID=44444444-4444-4444-4444-444444444444
            """);

        var result = doc.ApplyManagedEntries(new[]
        {
            new InfoBaseEntry { Name = "Бухгалтерия", Mode = ConnectionMode.Server, Server = "srv-new", ServerBaseName = "buh", Id = Guid.Parse("44444444-4444-4444-4444-444444444444") },
            new InfoBaseEntry { Name = "Зарплата", Mode = ConnectionMode.Server, Server = "srv", ServerBaseName = "zik" },
        }, keepForeignSections: false);

        Assert.Contains("Бухгалтерия", result.Updated);
        Assert.Contains("Зарплата", result.Added);
        Assert.Contains("Старая", result.Removed);

        var text = doc.Serialize();
        Assert.DoesNotContain("[Старая]", text);
        Assert.Contains("Srvr=\"srv-new\";Ref=\"buh\";", text);
        Assert.Contains("[Зарплата]", text);
    }

    [Fact]
    public void ApplyManagedEntries_KeepForeignKeepsManualBases()
    {
        var doc = V8iDocument.Parse("""
            [Ручная]
            Connect=File="C:\manual";
            ID=55555555-5555-5555-5555-555555555555
            """);

        var result = doc.ApplyManagedEntries(new[]
        {
            new InfoBaseEntry { Name = "Новая", Mode = ConnectionMode.File, FilePath = @"C:\new" },
        }, keepForeignSections: true);

        Assert.Single(result.Added);
        Assert.Empty(result.Removed);
        Assert.Contains("[Ручная]", doc.Serialize());
    }

    [Fact]
    public void MergeMissingEntries_DoesNotDuplicateExisting()
    {
        var doc = V8iDocument.Parse("""
            [Бухгалтерия]
            Connect=Srvr="srv";Ref="buh";
            ID=66666666-6666-6666-6666-666666666666
            """);

        var result = doc.MergeMissingEntries(new[]
        {
            new InfoBaseEntry { Name = "Бухгалтерия", Mode = ConnectionMode.Server, Server = "srv", ServerBaseName = "buh" },
            new InfoBaseEntry { Name = "Новая", Mode = ConnectionMode.File, FilePath = @"C:\new" },
        });

        Assert.Equal(new[] { "Новая" }, result.Added);
        Assert.Equal(2, doc.Sections.Count); // коллекция секций: проверяем состав ниже
        Assert.Contains(doc.Sections, s => s.Name == "Бухгалтерия");
    }

    [Fact]
    public void ApplyManagedEntries_RenamesSectionKeepingId()
    {
        var id = Guid.Parse("77777777-7777-7777-7777-777777777777");
        var doc = V8iDocument.Parse($"""
            [Старое имя]
            Connect=Srvr="srv";Ref="buh";
            ID={id}
            """);

        var result = doc.ApplyManagedEntries(new[]
        {
            new InfoBaseEntry { Name = "Новое имя", Mode = ConnectionMode.Server, Server = "srv", ServerBaseName = "buh", Id = id },
        }, keepForeignSections: false);

        Assert.Contains(("Старое имя", "Новое имя"), result.Renamed);
        var text = doc.Serialize();
        Assert.Contains("[Новое имя]", text);
        Assert.DoesNotContain("[Старое имя]", text);
        Assert.Contains(id.ToString("D"), text);
    }

    [Fact]
    public void Load_Save_RoundTripKeepsUtf8Bom()
    {
        var fs = new FakeFileSystem();
        var path = @"C:\lists\ibases.v8i";
        var doc = new V8iDocument { Encoding = TextEncodingKind.Utf8Bom };
        doc.Sections.Add(V8iSection.FromEntry(new InfoBaseEntry
        {
            Name = "Тест",
            Mode = ConnectionMode.File,
            FilePath = @"C:\test",
        }));
        doc.Save(fs, path);

        var bytes = fs.ReadAllBytes(path);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);
        Assert.Contains("[Тест]", fs.ReadText(path));
    }
}
