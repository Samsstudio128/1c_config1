# 1CBaseManager — Менеджер баз 1С

[![Сборка и EXE](https://github.com/Samsstudio128/1c_config1/actions/workflows/build.yml/badge.svg)](https://github.com/Samsstudio128/1c_config1/actions/workflows/build.yml)

Программа для Windows, которая **подключает информационные базы 1С сразу всем пользователям**
компьютера или терминального сервера. Вносите данные в одном окне — базы появляются в списке
запуска 1С у каждого пользователя, без ручной настройки профилей.

- Один **EXE**, установка .NET не требуется (Windows x64 и x86).
- **Клиент-серверная база:** название, сервер 1С, имя базы на сервере (Ref).
- **Файловая база:** путь к каталогу на диске (локальному или `\\сервер\папка`).
- Общий список через `CommonInfoBases` в `%ProgramData%\1C\1CEStart\1CEStart.cfg` — **все пользователи компьютера**.
- **Импорт готового списка** из `*.v8i` (личный `ibases.v8i`, общий список, «Сохранить ссылку в файл»).
- **Предпроверка перед применением**: конфигурация, дубли, доступность баз, права — ошибки блокируют запись.
- **Подпись EXE** при сборке и проверка обновлений из GitHub Releases.
- Сборки **x64 и x86** (`1CBaseManager.exe` / `1CBaseManager-x86.exe`).
- Аккуратное дополнение личных `ibases.v8i`, резервные копии, предпросмотр, журнал.
- Режим без интерфейса `--apply` для GPO/RMM.

## Скачать

- Готовый EXE: раздел **Releases** → тег **`latest`** (`1CBaseManager.exe`).
  Прямая ссылка: <https://github.com/Samsstudio128/1c_config1/releases/tag/latest>
- Версия **v1.1.0**: <https://github.com/Samsstudio128/1c_config1/releases/tag/v1.1.0>
- Прямая ссылка на последнюю сборку: <https://github.com/Samsstudio128/1c_config1/releases/latest/download/1CBaseManager.exe>
- Или: **Actions** → последняя сборка → артефакт `1CBaseManager-win-x64`.

Запускается обычным двойным щелчком; для применения изменений программа попросит права
администратора (UAC).

## Быстрый старт

1. Запустить `1CBaseManager.exe` от администратора.
2. «+ Добавить базу» → указать название, тип и данные:
   - серверная: сервер `srv-1c` (или `srv-1c:1541`) и имя базы на сервере `buh`;
   - файловая: путь `C:\1C\bases\buh` или `\\server\1c\buh`.
3. «Предпросмотр» → «Применить для всех пользователей».
4. Перезапустить 1С.

Подробно: **[docs/GUIDE.md](docs/GUIDE.md)**.

## Как это работает

1С читает личные списки из `%APPDATA%\1C\1CEStart\ibases.v8i`, а общий список — из параметра
`CommonInfoBases` в `%ProgramData%\1C\1CEStart\1CEStart.cfg` (действует на всех пользователей компьютера).
Программа создаёт общий `*.v8i` в `%ProgramData%\1CBaseManager\1c-lists` и прописывает его туда.

## Разработка

```
src/OneCBaseManager        приложение (WinForms, .NET 8)
tests/OneCBaseManager.Tests xUnit-тесты
docs/                      GUIDE.md, DEVELOPMENT.md, CHANGELOG.md, AI_HANDOFF.md
.github/workflows/build.yml сборка, тесты, EXE, релизы
```

```powershell
dotnet build 1CBaseManager.sln -c Release
dotnet test  1CBaseManager.sln -c Release
```

Публикация одним файлом выполняется в CI (`windows-latest`). Подробности — [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).

## Документация

| Файл | Для кого |
| --- | --- |
| [docs/GUIDE.md](docs/GUIDE.md) | администратор: установка, настройка, типовые проблемы |
| [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) | разработчик: структура, сборка, правила |
| [docs/CHANGELOG.md](docs/CHANGELOG.md) | журнал **каждого** изменения |
| [docs/AI_HANDOFF.md](docs/AI_HANDOFF.md) | передача проекта следующему агенту |
| [samples/config.example.json](samples/config.example.json) | пример конфигурации для массового развёртывания |

## Лицензия

MIT (см. LICENSE).
