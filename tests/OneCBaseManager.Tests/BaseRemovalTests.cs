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

/// <summary>
/// Регрессии, найденные при аудите: потеря данных и срыв обработки профилей.
/// </summary>
public class AuditRegressionTests
{
    // ── 1. Нестандартное содержимое файла не теряется при круге «чтение → запись» ──
    [Fact]
    public void RoundTrip_KeepsUnusualContent()
    {
        // Комментарии, «пустые» заголовки [], ключи до первой секции и нестандартные
        // ключи внутри секций — всё это чужие данные, их нельзя выбрасывать.
        const string original = """
            ; комментарий в начале
            []
            Common=что-то

            [База]
            Connect=File="C:\b";
            ID=11111111-1111-1111-1111-111111111111
            CustomKey=значение
            """;

        var text = V8iDocument.Parse(original).Serialize();

        Assert.Contains("; комментарий в начале", text);
        Assert.Contains("[]", text);
        Assert.Contains("Common=что-то", text);
        Assert.Contains("[База]", text);
        Assert.Contains("CustomKey=значение", text);
        Assert.Contains("Connect=File=\"C:\\b\";", text);
    }

    // ── 2. Сбой записи одного профиля не срывает остальные ────────────────────
    [Fact]
    public void Apply_OneBlockedProfile_DoesNotStopOthers()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var service = new ConfigApplyService(fs, env);

        var config = new AppConfig
        {
            Bases = new List<InfoBaseEntry>
            {
                // Персональная база: именно она пишется в личные ibases.v8i,
                // поэтому сбой записи воспроизводится на конкретном профиле.
                new()
                {
                    Name = "Бухгалтерия",
                    Mode = ConnectionMode.Server,
                    Server = "srv-1c",
                    ServerBaseName = "buh",
                    Audience = BaseAudience.SelectedUsers,
                    Users = new List<string> { "user1", "user2" },
                },
            },
            UpdateUserProfiles = true,
            ManageCommonFile = true,
            CreateBackups = false,
        };

        // Профили: два пользователя. Запись первому падает — второй должен быть обработан.
        // DiscoverUserProfiles ищет папки в C:\Users, поэтому создаём их напрямую.
        fs.EnsureDirectory(PathUtil.Combine(env.UsersRoot, "user1"));
        fs.EnsureDirectory(PathUtil.Combine(env.UsersRoot, "user2"));
        var first = service.GetUserIBasesPath(PathUtil.Combine(env.UsersRoot, "user1"));
        fs.FailWritesFor.Add(first);

        var report = service.Apply(config);

        // Ошибка зафиксирована предупреждением, но обработка дошла до второго профиля.
        Assert.Contains(report.Warnings, w => w.Contains("user1"));
        var second = service.GetUserIBasesPath(PathUtil.Combine(env.UsersRoot, "user2"));
        Assert.True(fs.FileExists(second));
        Assert.Contains("Srvr=", fs.ReadText(second));
    }

    // ── 3. Пустой список не стирает общий файл без подтверждения ─────────────
    [Fact]
    public void Apply_EmptyList_IsBlockedWithoutExplicitConfirmation()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var service = new ConfigApplyService(fs, env);
        var config = new AppConfig { Bases = new(), ManageCommonFile = true, CreateBackups = false };

        // Сначала общий файл существует (как после прошлого применения).
        var commonPath = config.GetCommonListPath(env);
        fs.WriteText(commonPath, "[Бухгалтерия]\nConnect=Srvr=\"srv-1c\";Ref=\"buh\";\n");

        var blocked = service.Apply(config);

        // Отказ с понятным объяснением, а не «нет ни одной включённой базы».
        Assert.Contains(blocked.Errors, e => e.Contains("удалило бы базы у ВСЕХ"));
        // Главное: файл не тронут, базы у пользователей остались.
        Assert.Contains("Бухгалтерия", fs.ReadText(commonPath));

        // С явным подтверждением сервис очищает файл — это осознанное действие.
        var allowed = new ConfigApplyService(fs, env) { AllowEmptyList = true };
        var report = allowed.Apply(config);
        Assert.Empty(report.Errors);
        Assert.DoesNotContain("Бухгалтерия", fs.ReadText(commonPath));
    }

    // ── 4. Дедупликация не трогает чужой общий файл в режиме «только дополнять» ──
    [Fact]
    public void Apply_DedupeDisabled_WhenCommonFileIsNotManaged()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var service = new ConfigApplyService(fs, env);
        var config = new AppConfig
        {
            Bases = new List<InfoBaseEntry>
            {
                new() { Name = "Наша", Mode = ConnectionMode.Server, Server = "srv-1c", ServerBaseName = "buh" },
            },
            ManageCommonFile = false,
            RemoveDuplicateBases = true,
            UpdateUserProfiles = false,
            CreateBackups = false,
        };

        var commonPath = config.GetCommonListPath(env);
        // Чужая секция с тем же подключением, но другим именем.
        fs.WriteText(commonPath,
            "[Чужая]\nConnect=Srvr=\"srv-1c\";Ref=\"buh\";\n\n"
            + "[Наша]\nConnect=Srvr=\"srv-1c\";Ref=\"buh\";\n");

        service.Apply(config);

        // Обещание режима «только дополняем»: ручные записи сохраняются.
        Assert.Contains("Чужая", fs.ReadText(commonPath));
        Assert.Contains("Наша", fs.ReadText(commonPath));
    }

    // ── 5. Копия общей базы в личном списке удаляется (иначе дубль в окне 1С) ──
    [Fact]
    public void Apply_RemovesStaleCopyOfCommonBaseFromPersonalList()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var service = new ConfigApplyService(fs, env);

        var config = new AppConfig
        {
            Bases = new List<InfoBaseEntry>
            {
                new() { Name = "Бухгалтерия", Mode = ConnectionMode.Server, Server = "srv-1c", ServerBaseName = "buh" },
            },
            ManageCommonFile = true,
            UpdateUserProfiles = true,
            CreateBackups = false,
        };

        // Так выглядел личный список после работы старой версии: общая база
        // была скопирована ещё и сюда, плюс своя ручная база пользователя.
        var userV8i = service.GetUserIBasesPath(PathUtil.Combine(env.UsersRoot, "user"));
        fs.WriteText(userV8i, """
            [Бухгалтерия]
            Connect=Srvr="srv-1c";Ref="buh";
            ID=11111111-1111-1111-1111-111111111111

            [Моя личная]
            Connect=File="C:\personal";
            """);

        service.Apply(config);

        var text = fs.ReadText(userV8i);

        // Дубль общей базы убран...
        Assert.DoesNotContain("[Бухгалтерия]", text);
        // ...а ручная база пользователя осталась нетронутой.
        Assert.Contains("[Моя личная]", text);
        Assert.Contains("C:\\personal", text);
    }
}

/// <summary>
/// Второй заход аудита: порт кластера и настройка резервных копий.
/// </summary>
public class AuditRound2Tests
{
    // ── 1. Порт кластера пишется отдельным ключом Port ─────────────────────────
    [Fact]
    public void BuildConnect_WritesPortAsSeparateKey()
    {
        var entry = new InfoBaseEntry
        {
            Name = "Бухгалтерия",
            Mode = ConnectionMode.Server,
            Server = "srv-1c:1541",
            ServerBaseName = "buh",
        };

        // «Srvr="srv-1c:1541"» 1С не понимает: порт должен быть отдельным ключом.
        Assert.Equal("Srvr=\"srv-1c\";Port=\"1541\";Ref=\"buh\";", entry.BuildConnect());

        // Порт по умолчанию не пишем — как сама 1С.
        entry.Server = "srv-1c:1540";
        Assert.Equal("Srvr=\"srv-1c\";Ref=\"buh\";", entry.BuildConnect());

        entry.Server = "srv-1c";
        Assert.Equal("Srvr=\"srv-1c\";Ref=\"buh\";", entry.BuildConnect());
    }

    // ── 2. Порт читается обратно при разборе файла ─────────────────────────────
    [Fact]
    public void ParseConnect_ReadsPortKey()
    {
        var mode = V8iDocument.ParseConnect(
            "Srvr=\"srv-1c\";Port=\"1541\";Ref=\"buh\";",
            out var server,
            out var serverBase,
            out _);

        Assert.Equal(ConnectionMode.Server, mode);
        Assert.Equal("srv-1c:1541", server);
        Assert.Equal("buh", serverBase);
    }

    // ── 3. Круг «запись → чтение» сохраняет порт ───────────────────────────────
    [Fact]
    public void Port_SurvivesRoundTrip()
    {
        var entry = new InfoBaseEntry
        {
            Name = "Бухгалтерия",
            Mode = ConnectionMode.Server,
            Server = "srv-1c:1640",
            ServerBaseName = "buh",
        };

        // Записываем через документ и читаем обратно — как при реальном применении.
        var doc = new V8iDocument();
        doc.Sections.Add(V8iSection.FromEntry(entry));
        var text = doc.Serialize();
        Assert.Contains("Port=\"1640\"", text);

        var restored = V8iDocument.Parse(text).Entries.Single();
        Assert.Equal("srv-1c:1640", restored.Server);
    }

    // ── 4. Явный порт по умолчанию не создаёт дубль ────────────────────────────
    [Fact]
    public void NormalizeConnect_TreatsDefaultPortAsSameBase()
    {
        Assert.Equal(
            V8iDocument.NormalizeConnect("Srvr=\"srv\";Ref=\"buh\";"),
            V8iDocument.NormalizeConnect("Srvr=\"srv\";Port=\"1540\";Ref=\"buh\";"));

        // Нестандартный порт — другая база, склеивать нельзя.
        Assert.NotEqual(
            V8iDocument.NormalizeConnect("Srvr=\"srv\";Ref=\"buh\";"),
            V8iDocument.NormalizeConnect("Srvr=\"srv\";Port=\"1541\";Ref=\"buh\";"));
    }

    // ── 5. Настройка «Создавать резервные копии» действительно работает ────────
    [Fact]
    public void Apply_HonorsCreateBackupsSetting()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);

        var entry = new InfoBaseEntry
        {
            Name = "Бухгалтерия",
            Mode = ConnectionMode.Server,
            Server = "srv-1c",
            ServerBaseName = "buh",
        };

        // Сначала файл существует, чтобы было что бэкапить.
        var commonPath = Path.Combine(env.DataDirectory, "1c-lists", "1CBaseManager.v8i");
        fs.EnsureDirectory(Path.GetDirectoryName(commonPath)!);
        fs.WriteText(commonPath, "[Старая]\nConnect=Srvr=\"old\";Ref=\"old\";\n");

        var config = new AppConfig
        {
            Bases = new List<InfoBaseEntry> { entry },
            ManageCommonFile = true,
            UpdateUserProfiles = false,
            CreateBackups = false,
        };

        new ConfigApplyService(fs, env).Apply(config);

        // Копий нет: пользователь выключил их осознанно.
        var listsDirectory = Path.Combine(env.DataDirectory, "1c-lists");
        Assert.DoesNotContain(fs.EnumerateFiles(listsDirectory), f => f.EndsWith(".bak", StringComparison.OrdinalIgnoreCase));

        // С включённой настройкой копия появляется. Меняем состав списка, иначе
        // программа ничего не перезаписывает и бэкап (правильно) не создаётся.
        var withBackups = new AppConfig
        {
            Bases = new List<InfoBaseEntry>
            {
                entry,
                new() { Name = "Зарплата", Mode = ConnectionMode.Server, Server = "srv-1c", ServerBaseName = "zp" },
            },
            ManageCommonFile = true,
            UpdateUserProfiles = false,
            CreateBackups = true,
        };

        new ConfigApplyService(fs, env).Apply(withBackups);
        Assert.Contains(fs.EnumerateFiles(listsDirectory), f => f.EndsWith(".bak", StringComparison.OrdinalIgnoreCase));
    }
}
