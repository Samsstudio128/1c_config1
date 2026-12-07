using OneCBaseManager.Config;
using OneCBaseManager.Models;
using OneCBaseManager.Services;
using Xunit;

namespace OneCBaseManager.Tests;

/// <summary>
/// Удаление базы у пользователей, которым она больше не положена, и борьба с дублями.
/// Риск этих операций — удалить чужую базу, поэтому проверяем и «удалять», и «не удалять».
/// </summary>
public class BaseRemovalTests
{
    private const string BuhConnect = @"Srvr=""srv-1c"";Ref=""buh"";";

    private static V8iDocument docWith(params (string Name, string? Folder, string Connect)[] bases)
    {
        var text = string.Join("\n", bases.Select(b =>
            $"[{b.Name}]\nConnect={b.Connect}\nID={Guid.NewGuid():D}\n"
            + (b.Folder is null ? string.Empty : $"Folder={b.Folder}\n")));
        return V8iDocument.Parse(text);
    }

    // ---------- RemoveDuplicates ----------

    [Fact]
    public void RemoveDuplicates_DropsSameConnectionWithDifferentNames()
    {
        var doc = docWith(
            ("Бухгалтерия", null, BuhConnect),
            ("Бухгалтерия (копия)", null, BuhConnect));

        var result = doc.RemoveDuplicates();

        Assert.Single(doc.Entries);
        Assert.Equal("Бухгалтерия", doc.Entries[0].Name);
        Assert.Single(result.Removed);
    }

    [Fact]
    public void RemoveDuplicates_DropsSameNameAndFolder()
    {
        var doc = docWith(
            ("Бухгалтерия", null, BuhConnect),
            ("Бухгалтерия", null, @"Srvr=""srv-2"";Ref=""buh"";"));

        var result = doc.RemoveDuplicates();

        Assert.Single(doc.Entries);
        Assert.Single(result.Removed);
    }

    [Fact]
    public void RemoveDuplicates_KeepsDifferentConnections()
    {
        // Одна и та же база на разных серверах и база с тем же именем в другой папке — это не дубли.
        var doc = docWith(
            ("Бухгалтерия", null, @"Srvr=""srv-1c"";Ref=""buh"";"),
            ("Бухгалтерия", "Архив", @"Srvr=""srv-1c"";Ref=""buh-old"";"),
            ("Зарплата", null, @"Srvr=""srv-1c"";Ref=""zp"";"));

        var result = doc.RemoveDuplicates();

        Assert.Equal(3, doc.Entries.Count);
        Assert.Empty(result.Removed);
    }

    [Fact]
    public void RemoveDuplicates_IgnoresCaseAndSpacesInConnect()
    {
        var doc = docWith(
            ("Бухгалтерия", null, @"Srvr=""SRV-1C"";Ref=""BUH"";"),
            ("Бухгалтерия", null, @"Srvr = ""srv-1c"" ; Ref = ""buh"" ;"));

        doc.RemoveDuplicates();

        Assert.Single(doc.Entries);
    }

    [Fact]
    public void RemoveDuplicates_KeepsNonBaseSections()
    {
        var doc = V8iDocument.Parse("[Бухгалтерия]\nConnect=" + BuhConnect + "\n"
                                    + "\n[Служебная группа]\nOrderInList=1\n");

        doc.RemoveDuplicates();

        // Секция без Connect не является базой и не должна удаляться.
        Assert.Equal(2, doc.Sections.Count);
    }

    // ---------- RemoveManagedEntries ----------

    [Fact]
    public void RemoveManagedEntries_RemovesByConnect_EvenIfRenamed()
    {
        var doc = docWith(("Бухгалтерия (старая)", null, BuhConnect));

        var target = new InfoBaseEntry
        {
            Name = "Бухгалтерия",                 // имя другое
            Mode = ConnectionMode.Server,
            Server = "srv-1c",
            ServerBaseName = "buh",
        };

        var result = doc.RemoveManagedEntries(new[] { target });

        Assert.Empty(doc.Entries);
        Assert.Single(result.Removed);
    }

    [Fact]
    public void RemoveManagedEntries_RemovesById()
    {
        var id = Guid.NewGuid();
        var doc = V8iDocument.Parse($"[Бухгалтерия]\nConnect={BuhConnect}\nID={id:D}\n");

        var target = new InfoBaseEntry
        {
            Name = "Другое имя",
            Id = id,
            Mode = ConnectionMode.File,
            FilePath = @"C:\other",
        };

        doc.RemoveManagedEntries(new[] { target });

        Assert.Empty(doc.Entries);
    }

    [Fact]
    public void RemoveManagedEntries_KeepsOtherBases()
    {
        var doc = docWith(
            ("Бухгалтерия", null, BuhConnect),
            ("Зарплата", null, @"Srvr=""srv-1c"";Ref=""zp"";"),
            ("Моя личная", null, @"File=""C:\my\base"";"));

        var target = new InfoBaseEntry
        {
            Name = "Бухгалтерия",
            Mode = ConnectionMode.Server,
            Server = "srv-1c",
            ServerBaseName = "buh",
        };

        doc.RemoveManagedEntries(new[] { target });

        Assert.Equal(2, doc.Entries.Count);
        Assert.DoesNotContain(doc.Entries, e => e.Name == "Бухгалтерия");
        Assert.Contains(doc.Entries, e => e.Name == "Зарплата");
        Assert.Contains(doc.Entries, e => e.Name == "Моя личная");
    }

    [Fact]
    public void RemoveManagedEntries_SameNameDifferentConnection_IsKept()
    {
        // Пользователь сделал свою базу «Бухгалтерия» на другом сервере — её трогать нельзя.
        var doc = docWith(("Бухгалтерия", null, @"Srvr=""srv-2"";Ref=""other"";"));

        var target = new InfoBaseEntry
        {
            Name = "Бухгалтерия",
            Mode = ConnectionMode.Server,
            Server = "srv-1c",
            ServerBaseName = "buh",
        };

        var result = doc.RemoveManagedEntries(new[] { target });

        Assert.Single(doc.Entries);
        Assert.Empty(result.Removed);
    }

    [Fact]
    public void RemoveManagedEntries_EmptyList_ChangesNothing()
    {
        var doc = docWith(("Бухгалтерия", null, BuhConnect));

        var result = doc.RemoveManagedEntries(Array.Empty<InfoBaseEntry>());

        Assert.Single(doc.Entries);
        Assert.False(result.HasChanges);
    }

    // ---------- Применение целиком ----------

    [Fact]
    public void Apply_RemovesPersonalBaseFromUserNotSelected()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        fs.EnsureDirectory(env.DataDirectory);
        fs.EnsureDirectory(PathUtil.Combine(env.DataDirectory, "1c-lists"));

        var config = new AppConfig { UpdateUserProfiles = false };
        var personal = new InfoBaseEntry
        {
            Name = "Зарплата",
            Mode = ConnectionMode.Server,
            Server = "srv-1c",
            ServerBaseName = "zp",
            Audience = BaseAudience.SelectedUsers,
            Users = new List<string> { "ivanov" },   // НЕ admin
        };
        config.Bases.Add(personal);

        // Готовим: у admin эта база уже была в личном списке.
        var service = new ConfigApplyService(fs, env);
        var adminPath = service.GetUserIBasesPath(env.CurrentUserProfile);
        fs.WriteText(adminPath,
            "[Зарплата]\n"
            + "Connect=Srvr=\"srv-1c\";Ref=\"zp\";\n"
            + "ID=" + Guid.NewGuid().ToString("D") + "\n");

        service.Apply(config, dryRun: false);

        var text = fs.ReadText(adminPath);
        Assert.DoesNotContain("Зарплата", text);
    }

    [Fact]
    public void Apply_KeepsPersonalBaseForSelectedUser()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        fs.EnsureDirectory(env.DataDirectory);
        fs.EnsureDirectory(PathUtil.Combine(env.DataDirectory, "1c-lists"));

        var config = new AppConfig { UpdateUserProfiles = false };
        config.Bases.Add(new InfoBaseEntry
        {
            Name = "Зарплата",
            Mode = ConnectionMode.Server,
            Server = "srv-1c",
            ServerBaseName = "zp",
            Audience = BaseAudience.SelectedUsers,
            Users = new List<string> { "admin" },
        });

        var service = new ConfigApplyService(fs, env);
        service.Apply(config, dryRun: false);

        var adminPath = service.GetUserIBasesPath(env.CurrentUserProfile);
        var text = fs.ReadText(adminPath);
        Assert.Contains("Зарплата", text);
    }

    [Fact]
    public void Apply_DeduplicatesPersonalList()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        fs.EnsureDirectory(env.DataDirectory);
        fs.EnsureDirectory(PathUtil.Combine(env.DataDirectory, "1c-lists"));

        var config = new AppConfig { UpdateUserProfiles = false, RemoveDuplicateBases = true };
        config.Bases.Add(new InfoBaseEntry
        {
            Name = "Зарплата",
            Mode = ConnectionMode.Server,
            Server = "srv-1c",
            ServerBaseName = "zp",
            Audience = BaseAudience.SelectedUsers,
            Users = new List<string> { "admin" },
        });

        var service = new ConfigApplyService(fs, env);
        var adminPath = service.GetUserIBasesPath(env.CurrentUserProfile);
        fs.EnsureDirectory(PathUtil.GetDirectoryName(adminPath));

        // Пользователь сам скопировал базу: одна и та же база дважды.
        var connect = @"Srvr=""srv-1c"";Ref=""zp"";";
        fs.WriteText(adminPath,
            $"[Зарплата]\nConnect={connect}\nID={Guid.NewGuid():D}\n\n"
            + $"[Зарплата (копия)]\nConnect={connect}\nID={Guid.NewGuid():D}\n");

        service.Apply(config, dryRun: false);

        var text = fs.ReadText(adminPath);
        Assert.Equal(1, CountOccurrences(text, "Ref=\"zp\""));
    }

    [Fact]
    public void Apply_DedupeDisabled_KeepsManualDuplicates()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        fs.EnsureDirectory(env.DataDirectory);
        fs.EnsureDirectory(PathUtil.Combine(env.DataDirectory, "1c-lists"));

        var config = new AppConfig { UpdateUserProfiles = false, RemoveDuplicateBases = false };
        config.Bases.Add(new InfoBaseEntry
        {
            Name = "Зарплата",
            Mode = ConnectionMode.Server,
            Server = "srv-1c",
            ServerBaseName = "zp",
            Audience = BaseAudience.SelectedUsers,
            Users = new List<string> { "admin" },
        });

        var service = new ConfigApplyService(fs, env);
        var adminPath = service.GetUserIBasesPath(env.CurrentUserProfile);
        fs.EnsureDirectory(PathUtil.GetDirectoryName(adminPath));

        var connect = @"Srvr=""srv-1c"";Ref=""zp"";";
        fs.WriteText(adminPath,
            $"[Зарплата]\nConnect={connect}\nID={Guid.NewGuid():D}\n\n"
            + $"[Зарплата (копия)]\nConnect={connect}\nID={Guid.NewGuid():D}\n");

        service.Apply(config, dryRun: false);

        var text = fs.ReadText(adminPath);
        Assert.Equal(2, CountOccurrences(text, "Ref=\"zp\""));
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}
