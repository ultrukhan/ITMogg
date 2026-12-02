# Усунення секретних даних із відкритого коду (Sprint 8, #85)

## Проведена ревізія репозиторію

Перевірено всі файли в `src/`, `tests/`, `db/`, `.github/`, `doc/` на наявність захардкоджених паролів, API-ключів, токенів, рядків підключення до БД та незаігнорених конфігів.

### Що було виявлено та виправлено

1. **Захардкоджений демо-пароль у `DemoDataSeeder.cs`**
   - Раніше `DemoDataSeeder.DemoPassword` був константою у відкритому коді.
   - Тепер пароль береться зі змінної середовища `ROOMIESYNC_DEMO_PASSWORD` (або `Data:DemoPassword` у локальному `appsettings.Local.json`), а за її відсутності **генерується криптографічно стійким генератором** (`RandomNumberGenerator`) один раз на сесію запуску.
   - Підказка з демо-акаунтом на екрані входу (`LoginViewModel`) показується **лише** у режимі `InMemory` при увімкненому `SeedDemoData`, і ніколи — при роботі з `Postgres`.

2. **Ключ Gemini API (`GeminiOptions.cs`)**
   - Ключ ніколи не зберігається в коді: зчитується з `GEMINI_API_KEY` або локальної конфігурації (`appsettings.Local.json` / `ROOMIESYNC_Gemini__ApiKey`).
   - Значення-плейсхолдери (`YOUR_GEMINI_API_KEY`, `CHANGE_ME`, `<...>`) ігноруються і не надсилаються у зовнішній API.

3. **Рядок підключення до PostgreSQL (`DataServiceCollectionExtensions.cs`)**
   - Додано підтримку змінної середовища `ROOMIESYNC_CONNECTION_STRING` як резервного джерела, якщо `ConnectionStrings:RoomieSync` не задано в локальній конфігурації.

4. **Санітайзер логів (`LogSanitizer.cs`)**
   - Додано `MaskConnectionString` і `RedactSecrets` для маскування параметрів `Password=...` / `Pwd=...` та потенційних API-ключів (`AIza...`) у діагностичних повідомленнях.

5. **Безпечні шаблони та `.gitignore`**
   - Додано `src/RoomieSync.App/appsettings.json` із безпечними налаштуваннями за замовчуванням (`InMemory`, `UseMock: true`, порожні поля ключів) та шаблон `src/RoomieSync.App/appsettings.Example.json`.
   - У `.gitignore` додано `appsettings.Local.json`, `appsettings.*.local.json`, `appsettings.Development.json`, `appsettings.Production.json`, `.env`, `.env.*`, `*.secrets.json`, `*.pfx`, `*.pem`, `*.key`.

## Як налаштувати локальні секрети без коміту в Git

Варіант 1 — змінні середовища:

```powershell
$env:GEMINI_API_KEY = "ваш_ключ_gemini"
$env:ROOMIESYNC_CONNECTION_STRING = "Host=localhost;Database=roomiesync;Username=postgres;Password=ваш_пароль"
$env:ROOMIESYNC_DEMO_PASSWORD = "ваш_демо_пароль"
```

Варіант 2 — скопіювати `src/RoomieSync.App/appsettings.Example.json` у `src/RoomieSync.App/appsettings.Local.json` (файл ігнорується Git і автоматично підхоплюється при збірці).

## Автотести

Перевірено тестами [`SecretHygieneTests.cs`](../../tests/RoomieSync.Tests/SecretHygieneTests.cs).
