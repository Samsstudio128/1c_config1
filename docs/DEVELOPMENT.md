# Разработка

## Стек

- .NET 8, WinForms (`net8.0-windows`), C# 12.
- Публикация: `dotnet publish -r win-x64 --self-contained -p:PublishSingleFile=true` — один EXE.
- Манифест не подключаем вручную: SDK генерирует его сам, DPI задаётся `ApplicationHighDpiMode`.
  Запуск — без UAC; повышение прав предлагается в интерфейсе (кнопка «Применить»).
- Тесты: xUnit (`tests/OneCBaseManager.Tests`), запускаются на любом раннере, включая Linux:
  логика применения работает через `IFileSystem`/`IEnvironmentInfo` и не требует Windows.

## Структура

```
src/OneCBaseManager/
  Program.cs                 точка входа, режимы GUI и --apply
  Models/InfoBaseEntry.cs    модель базы и валидация
  Config/V8iDocument.cs      формат *.v8i (ibases.v8i, общий список)
  Config/OneCStartConfigFile.cs  формат 1CEStart.cfg
  Config/AppConfig.cs        config.json: список баз и настройки применения
  Config/TextFileFormat.cs   кодировки и переводы строк
  Services/ConfigApplyService.cs  применение: общий список, 1CEStart.cfg, профили, бэкапы
  Services/ConfigStore.cs    где лежит config.json, журнал
  Services/IFileSystem.cs    абстракция ФС (тесты)
  Services/IEnvironmentInfo.cs   каталоги Windows (тесты)
  Services/ConnectionTester.cs   проверка доступности баз
  Discovery/OneCPlatformDiscovery.cs  поиск установленных 1С
  UI/                        MainForm, BaseEditForm, SettingsForm, ApplyResultForm
tests/OneCBaseManager.Tests/ xUnit-тесты, FakeFileSystem, FakeEnvironment
docs/                        GUIDE.md (пользователям), этот файл, CHANGELOG.md, AI_HANDOFF.md
samples/config.example.json  пример конфигурации для GPO
```

## Локальная сборка (Windows)

```powershell
dotnet restore 1CBaseManager.sln
dotnet build 1CBaseManager.sln -c Release
dotnet test  1CBaseManager.sln -c Release
dotnet publish src/OneCBaseManager/OneCBaseManager.csproj -c Release -r win-x64 --self-contained `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o out
# результат: out\1CBaseManager.exe
```

## Локальная сборка (Linux/macOS)

Компиляция WinForms на Linux возможна, если установлен Windows Desktop targeting pack
(обычно ставится вместе с SDK). Тесты работают всегда, так как не трогают Windows API:

```bash
dotnet test 1CBaseManager.sln -c Release
```

Публикация EXE — в CI (`.github/workflows/build.yml`, `runs-on: windows-latest`).

## CI

Workflow **«Сборка и EXE»**:

1. `dotnet restore/build/test` на `windows-latest`;
2. `dotnet publish` в один файл;
3. артефакт `1CBaseManager-win-x64` с EXE, SHA256 и инструкцией;
4. релиз `latest` при каждом пуше в `main`;
5. релиз версии при пуше тега `v1.2.3`.

## Правила изменения кода

1. Любая правка форматов 1С — с тестом в `tests/OneCBaseManager.Tests`.
2. Файлы 1С меняются **только** через `V8iDocument`/`OneCStartConfigFile` и `IFileSystem`;
   никаких `File.WriteAllText` в обход (кроме `ConfigStore` для config.json и журнала).
3. Перед записью — резервная копия; сервис `ConfigApplyService` обязан оставаться идемпотентным
   (повторный запуск без изменений в конфигурации не должен менять файлы).
4. Новый пользовательский сценарий — отразить в `docs/GUIDE.md` и `docs/CHANGELOG.md`.
5. После изменений — `dotnet test` и обновление `docs/CHANGELOG.md`.

## Тег latest

Релиз `latest` пересоздаётся на каждый пуш в main. Тег `latest` автоматически **не** двигается
(ограничение action-gh-release) — его синхронизирует workflow «Проверка тега latest»
после успешной сборки. При расхождении проверяйте вкладку Actions → «Проверка тега latest».

## Как выпустить новую версию

1. Обновите `<Version>` в `src/OneCBaseManager/OneCBaseManager.csproj` (опционально; CI берёт версию из тега).
2. Запишите изменения в `docs/CHANGELOG.md`.
3. `git tag v1.1.0 && git push origin v1.1.0` — CI соберёт и опубликует релиз.
