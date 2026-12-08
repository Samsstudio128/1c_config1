using OneCBaseManager.Config;
using OneCBaseManager.Models;
using OneCBaseManager.Services;
using Xunit;

namespace OneCBaseManager.Tests;

/// <summary>Построчный дифф: честное сравнение, а не множества строк.</summary>
public class TextDiffTests
{
    [Fact]
    public void Compute_FindsSingleChangedLine()
    {
        var diff = TextDiff.Compute("a\nb\nc\n", "a\nB!\nc\n");

        Assert.Contains(diff, d => d.Kind == DiffKind.Removed && d.Text == "b");
        Assert.Contains(diff, d => d.Kind == DiffKind.Added && d.Text == "B!");
        // Неизменённые строки вокруг изменения сохранены как контекст.
        Assert.Contains(diff, d => d.Kind == DiffKind.Same && d.Text == "a");
        Assert.Contains(diff, d => d.Kind == DiffKind.Same && d.Text == "c");
    }

    [Fact]
    public void Compute_SeesReordering()
    {
        // Раньше сравнение по множествам считало это «без изменений».
        var diff = TextDiff.Compute("[A]\nConnect=1;\n[B]\nConnect=2;\n", "[B]\nConnect=2;\n[A]\nConnect=1;\n");

        Assert.Contains(diff, d => d.Kind == DiffKind.Added);
        Assert.Contains(diff, d => d.Kind == DiffKind.Removed);
    }

    [Fact]
    public void Compute_DetectsAddedSection()
    {
        var before = "[Старая]\nConnect=File=\"C:\\old\";\n";
        var after = "[Старая]\nConnect=File=\"C:\\old\";\n\n[Новая]\nConnect=File=\"C:\\new\";\n";

        var diff = TextDiff.Compute(before, after);

        Assert.Contains(diff, d => d.Kind == DiffKind.Added && d.Text.Contains("Новая"));
        Assert.DoesNotContain(diff, d => d.Kind == DiffKind.Removed && d.Text.Contains("Старая"));
    }

    [Fact]
    public void Compute_EmptyWhenIdentical()
    {
        var text = "[A]\nConnect=1;\n";
        var diff = TextDiff.Compute(text, text);

        Assert.DoesNotContain(diff, d => d.Kind is DiffKind.Added or DiffKind.Removed);
    }

    [Fact]
    public void Compute_CollapsesLongUnchangedRegions()
    {
        var lines = Enumerable.Range(0, 200).Select(i => $"line{i}").ToList();
        var before = string.Join("\n", lines) + "\n";
        var changed = lines.ToList();
        changed[150] = "ИЗМЕНЕНО";
        var after = string.Join("\n", changed) + "\n";

        var diff = TextDiff.Compute(before, after);

        // Код возврата короткий: сотни одинаковых строк не вываливаются в окно.
        Assert.True(diff.Count < 30, $"строк диффа: {diff.Count}");
        Assert.Contains(diff, d => d.Kind == DiffKind.Added && d.Text == "ИЗМЕНЕНО");
        Assert.Contains(diff, d => d.Kind == DiffKind.Skipped);
    }

    [Fact]
    public void Compute_HandlesEmptyBefore()
    {
        var diff = TextDiff.Compute(string.Empty, "[A]\nConnect=1;\n");
        Assert.Contains(diff, d => d.Kind == DiffKind.Added && d.Text == "[A]");
    }
}

/// <summary>Откат: файлы возвращаются ровно в состояние «до применения».</summary>
public class RollbackTests
{
    private static AppConfig ConfigWith(params InfoBaseEntry[] entries) => new()
    {
        Bases = entries.ToList(),
        UpdateUserProfiles = true,
        ManageCommonFile = true,
        CreateBackups = true,
    };

    private static InfoBaseEntry ServerBase(string name = "Бухгалтерия", string @ref = "buh") => new()
    {
        Name = name,
        Mode = ConnectionMode.Server,
        Server = "srv-1c",
        ServerBaseName = @ref,
    };

    [Fact]
    public void Rollback_RestoresPreviousContent()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var config = ConfigWith(ServerBase());
        var path = config.GetCommonListPath(env);

        // Прежнее содержимое было — откат обязан вернуть именно его.
        fs.EnsureDirectory(Path.GetDirectoryName(path)!);
        const string original = "[Старая]\nConnect=Srvr=\"old\";Ref=\"old\";\n";
        fs.WriteText(path, original);

        var report = new ConfigApplyService(fs, env).Apply(config);
        Assert.Contains("Бухгалтерия", fs.ReadText(path));

        var rollback = new RollbackService(fs).Rollback(report);

        Assert.True(rollback.Success, string.Join("\n", rollback.Errors));

        // Сравниваем нормализованно: .v8i пишется с CRLF, и откат сохраняет
        // формат файла, а не исходные переводы строк.
        Assert.Equal(
            TextFileFormat.NormalizeNewLines(original),
            TextFileFormat.NormalizeNewLines(fs.ReadText(path)));
    }

    [Fact]
    public void Rollback_RemovesFilesCreatedByApply()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var config = ConfigWith(ServerBase());

        var report = new ConfigApplyService(fs, env).Apply(config);
        var path = config.GetCommonListPath(env);
        Assert.True(fs.FileExists(path));

        // Файла до применения не было — откат его удаляет.
        new RollbackService(fs).Rollback(report);

        Assert.False(fs.FileExists(path));
    }

    [Fact]
    public void Rollback_KeepsUserFilesUnchanged()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var userList = @"C:\Users\user\AppData\Roaming\1C\1CEStart\ibases.v8i";

        // Личная база пользователя не должна пострадать ни от применения, ни от отката.
        const string personal = "[Моя личная]\nConnect=File=\"C:\\personal\";\n";
        fs.WriteText(userList, personal);

        var config = ConfigWith(ServerBase());
        var report = new ConfigApplyService(fs, env).Apply(config);

        new RollbackService(fs).Rollback(report);

        Assert.Contains("[Моя личная]", fs.ReadText(userList));
    }

    [Fact]
    public void Rollback_SecondCallIsNoOp()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var config = ConfigWith(ServerBase());
        var report = new ConfigApplyService(fs, env).Apply(config);

        var service = new RollbackService(fs);
        service.Rollback(report);
        var second = service.Rollback(report);

        Assert.True(second.Success);
        Assert.Empty(second.Restored);
        Assert.Empty(second.Removed);
    }

    [Fact]
    public void CanRollback_FalseWithoutSnapshots()
    {
        var report = new ApplyReport();
        report.Changes.Add(new FileChange
        {
            Path = @"C:\x\ibases.v8i",
            Role = ConfigFileRole.UserIBases,
            Change = "что-то",
        });

        Assert.False(RollbackService.CanRollback(report));
    }

    [Fact]
    public void CanRollback_TrueWithSnapshot()
    {
        var report = new ApplyReport();
        report.Changes.Add(new FileChange
        {
            Path = @"C:\x\ibases.v8i",
            Role = ConfigFileRole.UserIBases,
            Change = "что-то",
            Before = "[]",
            After = "[A]",
        });

        Assert.True(RollbackService.CanRollback(report));
    }

    // ── Аудит отката: кодировка, чужие данные, ручные правки ──────────────────
    [Fact]
    public void Rollback_RestoresUtf16CfgInSameEncoding()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var config = ConfigWith(ServerBase());
        var cfgPath = PathUtil.Combine(env.ProgramData1CStartDirectory, "1CEStart.cfg");

        // Файл существовал в UTF-16LE (как его пишет 1С) и был перезаписан применением.
        fs.WriteAllBytes(cfgPath, TextFileFormat.Encode("CommonInfoBases=\r\n", TextEncodingKind.Utf16Le));
        var report = new ConfigApplyService(fs, env).Apply(config);
        Assert.True(fs.FileExists(cfgPath));

        // Пользователь удалил файл, затем нажал «Отменить применение».
        fs.DeleteFile(cfgPath);
        new RollbackService(fs).Rollback(report);

        Assert.True(fs.FileExists(cfgPath));

        // Главное: кодировка та же, что была до применения (UTF-16LE, а не UTF-8).
        var bytes = fs.ReadAllBytes(cfgPath);
        Assert.True(bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE,
            "1CEStart.cfg должен восстанавливаться в UTF-16LE, иначе 1С его не прочитает");
    }

    [Fact]
    public void Rollback_KeepsFileThatWasEditedAfterApply()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var config = ConfigWith(
            new InfoBaseEntry
            {
                Name = "Зарплата",
                Mode = ConnectionMode.Server,
                Server = "srv-1c",
                ServerBaseName = "zp",
                Audience = BaseAudience.SelectedUsers,
                Users = new List<string> { "user" },
            });

        var report = new ConfigApplyService(fs, env).Apply(config);
        var service = new ConfigApplyService(fs, env);
        var userList = service.GetUserIBasesPath(PathUtil.Combine(env.UsersRoot, "user"));
        Assert.True(fs.FileExists(userList));

        // После применения пользователь дописал свою базу — откат не должен её стереть.
        fs.WriteText(userList, fs.ReadText(userList) + "\n[Моя база]\nConnect=File=\"C:\\mine\";\n");

        var rollback = new RollbackService(fs).Rollback(report);

        Assert.True(fs.FileExists(userList), "файл с ручными правками удалять нельзя");
        Assert.Contains("[Моя база]", fs.ReadText(userList));
        Assert.Contains(rollback.Skipped, s => s.Contains("изменён после применения"));
    }

    [Fact]
    public void Rollback_MakesBackupBeforeOverwrite()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var config = ConfigWith(ServerBase());
        var path = config.GetCommonListPath(env);
        fs.EnsureDirectory(Path.GetDirectoryName(path)!);
        fs.WriteText(path, "[Старая]\nConnect=Srvr=\"old\";Ref=\"old\";\n");

        var report = new ConfigApplyService(fs, env).Apply(config);

        // Правка после применения: откат её перезапишет, но обязан оставить копию.
        fs.WriteText(path, fs.ReadText(path) + "\n[Ручная]\nConnect=File=\"C:\\manual\";\n");

        new RollbackService(fs).Rollback(report);

        var directory = Path.GetDirectoryName(path)!;
        Assert.Contains(fs.EnumerateFiles(directory), f => f.EndsWith(".rollback.bak", StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Массовое назначение аудитории меняет сразу все выбранные базы.</summary>
public class BulkAudienceTests
{
    [Fact]
    public void ApplyManagedEntries_RespectsAudienceChangeWithoutRenaming()
    {
        // Массовое изменение аудитории не должно переименовывать базы:
        // меняется только «кому», Connect и имя остаются.
        var doc = V8iDocument.Parse("[Бухгалтерия]\nConnect=Srvr=\"srv\";Ref=\"buh\";\nID=11111111-1111-1111-1111-111111111111\n");

        var entry = new InfoBaseEntry
        {
            Name = "Бухгалтерия",
            Mode = ConnectionMode.Server,
            Server = "srv",
            ServerBaseName = "buh",
            Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Audience = BaseAudience.SelectedUsers,
            Users = new List<string> { "user" },
        };

        doc.ApplyManagedEntries(new[] { entry }, keepForeignSections: false);

        var text = doc.Serialize();
        Assert.Contains("[Бухгалтерия]", text);
        Assert.Contains("Srvr=\"srv\";Ref=\"buh\";", text);
    }

    [Fact]
    public void AudienceChange_PersonalBaseReachesOnlyChosenUser()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);

        var entry = new InfoBaseEntry
        {
            Name = "Зарплата",
            Mode = ConnectionMode.Server,
            Server = "srv-1c",
            ServerBaseName = "zp",
            Audience = BaseAudience.SelectedUsers,
            Users = new List<string> { "user" },
        };

        var config = new AppConfig
        {
            Bases = new List<InfoBaseEntry> { entry },
            ManageCommonFile = true,
            CreateBackups = false,
        };

        new ConfigApplyService(fs, env).Apply(config);

        var service = new ConfigApplyService(fs, env);
        var userList = service.GetUserIBasesPath(PathUtil.Combine(env.UsersRoot, "user"));
        var adminList = service.GetUserIBasesPath(env.CurrentUserProfile);

        Assert.Contains("Зарплата", fs.ReadText(userList));
        Assert.False(fs.FileExists(adminList) && fs.ReadText(adminList).Contains("Зарплата"));
    }
}

/// <summary>
/// Аудит v1.6.1: дифф, откат и запись файлов на краевых случаях.
/// </summary>
public class AuditV161Tests
{
    [Fact]
    public void Diff_ShowsSkippedMarkerWhenUnchangedFileIsTruncated()
    {
        // Файл без изменений: окно показывает начало. Без «…» выглядело бы,
        // будто в файле всего три строки, — администратор искал бы пропажу.
        var text = "1\n2\n3\n4\n5\n";
        var diff = TextDiff.Compute(text, text);

        Assert.Contains(diff, d => d.Kind == DiffKind.Skipped);
        Assert.Equal(4, diff.Count);
    }

    [Fact]
    public void HasChanges_IgnoresNewLineStyleOnly()
    {
        // V8i пишет CRLF, а исходник мог прийти с LF: это не изменение,
        // и окно не должно обещать «+0 / −0».
        Assert.False(TextDiff.HasChanges("a\nb\n", "a\r\nb\r\n"));
        Assert.False(TextDiff.HasChanges("[A]\n", "[A]\r\n"));
        Assert.True(TextDiff.HasChanges("a\nb\n", "a\nc\n"));
        Assert.True(TextDiff.HasChanges(null, "[A]\n"));
    }

    [Fact]
    public void HasChanges_EmptyAndNullAreSame()
    {
        Assert.False(TextDiff.HasChanges(null, string.Empty));
        Assert.False(TextDiff.HasChanges(string.Empty, string.Empty));
    }

    [Fact]
    public void RollbackableCount_IgnoresChangesWithoutSnapshot()
    {
        var report = new ApplyReport();
        report.Changes.Add(new FileChange
        {
            Path = @"C:\Data\1c-lists\ibases.v8i",
            Role = ConfigFileRole.CommonList,
            Change = "общий список баз",
            Before = "[A]\n",
            After = "[B]\n",
            ExistedBefore = true,
        });
        report.Changes.Add(new FileChange
        {
            Path = @"C:\ProgramData\1C\1CEStart\1CEStart.cfg",
            Role = ConfigFileRole.Machine1CEStartCfg,
            Change = "подключён общий список баз",
            Before = null,
            After = "CommonInfoBases=x\n",
            ExistedBefore = true,
        });
        report.Changes.Add(new FileChange
        {
            Path = @"C:\Users\user\AppData\Roaming\1C\1CEStart\ibases.v8i",
            Role = ConfigFileRole.UserIBases,
            Change = "личный список баз",
            Before = string.Empty,
            After = "[A]\n",
            ExistedBefore = false,
        });

        // Второй файл пришёл от старой версии: снимка «до» нет, вернуть нечего.
        Assert.Equal(2, RollbackService.RollbackableCount(report));
    }

    [Fact]
    public void RollbackableCount_EmptyReportIsZero()
    {
        Assert.Equal(0, RollbackService.RollbackableCount(null));
        Assert.Equal(0, RollbackService.RollbackableCount(new ApplyReport()));
    }

    [Fact]
    public void Apply_RemovesLeftoverStagedFileNearList()
    {
        // Запись атомарная, но версии до неё могли оставить «ibases.v8i.new».
        // Мусор рядом с настоящим списком путает администратора.
        var env = FakeEnvironment.CreateStandard(out var fs);
        // Путь берём у конфигурации: имя общего файла настраиваемое, и зашитое
        // в тест «ibases.v8i» проверяло бы совсем другой файл.
        var path = new AppConfig().GetCommonListPath(env);

        var entry = new InfoBaseEntry
        {
            Name = "Бухгалтерия",
            Mode = ConnectionMode.Server,
            Server = "srv",
            ServerBaseName = "buh",
            Audience = BaseAudience.AllUsers,
        };
        var config = new AppConfig
        {
            Bases = new List<InfoBaseEntry> { entry },
            ManageCommonFile = true,
            CreateBackups = true,
        };

        // Файл уже есть (иначе бэкапа не будет) плюс осиротевший «.new».
        fs.WriteText(path, "[Старая]\nConnect=1;\n");
        fs.WriteText(path + ".new", "обрезанный");

        new ConfigApplyService(fs, env).Apply(config);

        Assert.True(fs.FileExists(path));
        Assert.False(fs.FileExists(path + ".new"));
    }
}
