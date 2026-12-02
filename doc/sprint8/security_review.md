# Базова перевірка безпеки та звіт про ризики (Sprint 8, #86)

**Дата перевірки:** 2026-12-03  
**Обсяг перевірки:** `RoomieSync.Core`, `RoomieSync.Data`, `RoomieSync.Services`, `RoomieSync.App`, `RoomieSync.Tests`, `db/schema.sql`, `.github/workflows/ci.yml`  
**Методи перевірки:**
1. Аналіз вразливостей NuGet-залежностей (`dotnet list RoomieSync.sln package --vulnerable --include-transitive`).
2. Статичний пошук секретних даних у коді та конфігураціях (виконано в межах [#85](secrets.md)).
3. Автоматизовані тести безпеки: [`SecurityTests.cs`](../../tests/RoomieSync.Tests/SecurityTests.cs), [`InputValidationTests.cs`](../../tests/RoomieSync.Tests/InputValidationTests.cs), [`LoggingTests.cs`](../../tests/RoomieSync.Tests/LoggingTests.cs), [`ExceptionLoggingProxyTests.cs`](../../tests/RoomieSync.Tests/ExceptionLoggingProxyTests.cs).
4. Ручний аудит SQL-запитів (ADO.NET / Npgsql), автентифікації, контролю доступу, файлового введення/виведення, експорту CSV/PDF та обробки винятків.

---

## 1. Реєстр ризиків та вжиті заходи

| № | Ризик | Рівень | Вжитий захід | Де в коді | Чим перевірено |
|---|---|---|---|---|---|
| 1 | **SQL-ін'єкція в PostgreSQL** | Високий | Усі запити виконуються виключно через параметризовані команди (`@p`) без конкатенації користувацьких даних у SQL | `PgRepositories.cs`, `DbExtensions.P(...)` | Аудит коду + `AuthService_RejectsSqlInjectionPayloadInEmail` |
| 2 | **Витік або слабке зберігання паролів** | Високий | PBKDF2-SHA256, 100 000 ітерацій, унікальна 16-байтна криптографічна сіль, порівняння за сталий час (`FixedTimeEquals`) | `Pbkdf2PasswordHasher.cs` | `PasswordHasher_ProducesUniqueSaltedHashesForIdenticalPasswords` |
| 3 | **Підбір пароля (Brute-force)** | Середній | Політика складності пароля (`>= 8` символів, велика/мала літера/цифра) + блокування облікового запису на 60 с після 3 невдалих спроб | `AuthService.cs`, `InputValidator.cs` | `AuthService_LocksAccountAfterThreeFailedAttempts_EvenWithCorrectPassword` |
| 4 | **Несанкціоновані дії учасників** | Середній | Блокування входу для неактивних учасників; заборона видалення адміністратора; двокрокове підтвердження видалення витрат та погашення боргів (сторонній учасник відхиляється) | `AuthService.cs`, `ExpenseService.cs`, `BalanceService.cs`, `HouseholdService.cs` | `AuthService_RejectsInactiveMemberLogin`, `ExpenseService_BlocksNonParticipantFromDeletingExpense`, `BalanceService_BlocksThirdPartyFromConfirmingSettlement`, `HouseholdService_PreventsDeletingHouseholdAdmin` |
| 5 | **Витік технічних деталей помилок у UI** | Середній | На рівні UI винятки інфраструктури перехоплюються і замінюються на узагальнене повідомлення `ViewModelBase.UnexpectedErrorMessage`, а стек-трейси пишуться лише у файли журналів через `ILogger` та `ExceptionLoggingProxy` | `App.xaml.cs`, `ViewModelBase.cs`, `DialogViewModel.cs`, `ExceptionLoggingProxy.cs` | `ExceptionLoggingProxyTests`, `ExceptionLoggingProxy_ForwardsTechnicalFailureToCallback_WithoutSwallowing` |
| 6 | **Витік секретів і персональних даних у логах / коді** | Середній | Маскування email (`m***@roomiesync.app`), імен файлів, рядків підключення й API-ключів (`LogSanitizer`); винесення ключів у змінні середовища / ігнорований `appsettings.Local.json` (див. [secrets.md](secrets.md)) | `LogSanitizer.cs`, `GeminiOptions.cs`, `DemoDataSeeder.cs`, `.gitignore` | `LoggingTests`, `AuthService_FailedLoginLogsNeverExposePassword`, `AuthService_FailedLoginLogsMaskEmailAddress` |
| 7 | **Path traversal та завантаження шкідливих файлів** | Середній | Відхилення `..` і керівних символів у шляхах (`InputValidator.ValidateFilePathWithExtension`), перевірка розширення (`.jpg`, `.jpeg`, `.png`), перевірка магічних байтів заголовка файлу, ліміти розміру (20 МБ на чек, 2 ГБ загалом, 50 МБ на бекап) | `InputValidator.cs`, `BackupService.cs` (`ReceiptStorageService`) | `BackupService_RejectsPathTraversalInExportPath`, `ExportService_RejectsPathTraversalInCsvPath`, `ReceiptStorage_RejectsExecutableFileExtension`, `InputValidationTests` |
| 8 | **CSV Formula Injection** | Низький | Нейтралізація значень, що починаються з `=`, `+`, `-`, `@`, префіксом `'` перед записом у CSV | `ExportService.Csv(...)` | `ExportService_NeutralizesCsvFormulaInjection` |
| 9 | **Log Injection (CRLF) та некоректні дані** | Низький | Відхилення керівних символів (`\r`, `\n`, `\0`), перевірка діапазонів сум (`0.01 .. 1_000_000`) та дат, валідація структури JSON при відновленні бекапу | `InputValidator.cs`, `ExpenseService.cs`, `BackupService.cs` | `ExpenseService_RejectsCrlfLogInjectionInTitle`, `BackupService_RejectsMalformedJsonBackup`, `InputValidationTests` |
| 10 | **Вразливості у сторонніх бібліотеках (NuGet)** | Низький | Перевірка транзитивних і прямих залежностей команди `dotnet list package --vulnerable --include-transitive` | Усі `.csproj` файли рішення | 0 вразливих пакетів (результат нижче) |

---

## 2. Перевірка залежностей на відомі вразливості

Команда запуску:
```powershell
dotnet list RoomieSync.sln package --vulnerable --include-transitive
```

Фактичний вивід:
```text
The given project `RoomieSync.Core` has no vulnerable packages given the current sources.
The given project `RoomieSync.Data` has no vulnerable packages given the current sources.
The given project `RoomieSync.Services` has no vulnerable packages given the current sources.
The given project `RoomieSync.App` has no vulnerable packages given the current sources.
The given project `RoomieSync.Tests` has no vulnerable packages given the current sources.
```

У проєкті **не виявлено жодного вразливого пакету** (включно з `Npgsql 8.0.5`, `Serilog 4.1.0`, `CommunityToolkit.Mvvm 8.3.2` та транзитивними залежностями).

---

## 3. Залишкові ризики та рекомендації (Sprint 9)

1. **TLS для PostgreSQL у проді:** у локальній розробці використовується локальне підключення, а при розгортанні на віддаленому сервері в рядку підключення `ROOMIESYNC_CONNECTION_STRING` слід обов'язково вказувати `SslMode=Require;Trust Server Certificate=false`.
2. **GitHub Code Security:** увімкнути **Dependabot alerts** і **Secret scanning** у налаштуваннях репозиторію (`Settings → Code security`), щоб автоматично отримувати сповіщення про нові CVE.
3. **Шифрування бекапу:** JSON-бекап (`HouseholdBackupPackage`) містить хеші та солі акаунтів; файл експортується лише локально за запитом користувача, а за потреби його варто додатково шифрувати паролем у наступних версіях.
