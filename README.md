# ITMogg — Shared Household Expense & Chore Tracker

**Course Project:** Software Engineering, Part 1  
**Program:** Computer Science, 3rd Year  
**Institution:** Ivan Franko National University of Lviv (LNU)

## 💡 What does "ITMogg" mean?
The word "Mogg" (or "Mog") is popular youth internet slang that means to outshine, eclipse, or dominate someone. Therefore, **ITMogg** playfully implies that our team completely outclasses, outshines, and dominates the competition in the field of Information Technology.

## 📌 The Problem
Roommates and shared-household members constantly disagree about who owes what for shared purchases, and chores go untracked or unevenly split. Manual tracking (spreadsheets, group chats) is tedious to maintain and gets abandoned within weeks — leading to disputes and unfair distribution of both cost and effort.

## 🎯 Target Users
- Student roommates sharing an apartment
- Dorm residents splitting groceries & bills
- Small shared households (2–6 people)
- Anyone tired of spreadsheets & IOUs

## ✨ Core Features
1. **Expense Splitting:** Manual entry or AI-parsed receipt photos (Gemini API), split equally, by amount, or by %.
2. **Smart Settlement:** Debt-simplification algorithm computes the minimum number of payments to settle everyone up.
3. **Chore Tracking:** Recurring chores with auto-rotation, completion history, and fairness tracking.
4. **Dashboard & Reports:** Balances, upcoming chores, and spending charts at a glance; CSV/PDF export.

## 🚀 Run RoomieSync locally

### Requirements

- Windows: the application uses WPF and targets `net8.0-windows`.
- Git, to clone the repository.
- The **.NET 8 SDK** (the SDK includes the runtime needed to build and run the app).
- PostgreSQL is optional. The default configuration uses in-memory storage and does not need a database server.
- No official minimum RAM or disk requirements are defined by the project. As a local development recommendation, use a computer with 8 GB RAM and at least 2 GB of free disk space for the SDK, NuGet packages, and build outputs. An IDE and PostgreSQL need additional resources.

You can use the .NET CLI, or Visual Studio 2022 with the **.NET desktop development** workload.

### 1. Clone the repository

Open PowerShell and run:

```powershell
git clone https://github.com/ultrukhan/ITMogg.git
Set-Location ITMogg
```

### 2. Restore, build, and run

Run these commands from the repository root:

```powershell
dotnet --info
dotnet restore RoomieSync.sln
dotnet build RoomieSync.sln --configuration Release
dotnet run --project src\RoomieSync.App\RoomieSync.App.csproj
```

The app starts with the default `InMemory` data provider and demo data. No database setup or API key is required for this mode. In-memory data is temporary and is lost when the application closes.

To run the automated tests:

```powershell
dotnet test tests\RoomieSync.Tests\RoomieSync.Tests.csproj --configuration Release
```

### 3. Optional: use PostgreSQL

Install and start a local PostgreSQL server, then create a database and a dedicated user. For example, connect to PostgreSQL as an administrator with `psql` and run:

```sql
CREATE USER roomiesync_user WITH PASSWORD 'replace-with-a-local-password';
CREATE DATABASE roomiesync OWNER roomiesync_user;
```

In the same PowerShell window that you will use to start the app, set the connection settings:

```powershell
$env:ROOMIESYNC_Data__Provider = "Postgres"
$env:ROOMIESYNC_ConnectionStrings__RoomieSync = "Host=localhost;Port=5432;Database=roomiesync;Username=roomiesync_user;Password=replace-with-a-local-password"
dotnet run --project src\RoomieSync.App\RoomieSync.App.csproj
```

These environment variables apply only to the current PowerShell window. Replace the example password with your own local password; do not commit real credentials to the repository.

At startup, the app connects to the database and creates or updates its tables using the embedded [`db/schema.sql`](db/schema.sql). You do not need to run that SQL file manually. Demo data is enabled by default and is added to an empty database; to disable it, set `$env:ROOMIESYNC_Data__SeedDemoData = "false"` before launching.

### 4. Optional: enable Gemini receipt recognition

Without a Gemini API key, the app uses its mock receipt parser. To enable Gemini, set your key in the current PowerShell window before starting the app:

```powershell
$env:GEMINI_API_KEY = "your-gemini-api-key"
dotnet run --project src\RoomieSync.App\RoomieSync.App.csproj
```

Keep the key private and do not commit it. The app can also be run without Gemini; receipt parsing will use the mock implementation.

## 👥 Team & Responsibilities
- **Svyatoslav** (Frontend + AI Integration): UI shell/navigation; Gemini receipt-parsing integration & review screen.
- **Anna** (Frontend): Expense entry, balances/settlement screens, dashboard & reports UI.
- **Uliana** (Backend): Household/expense data model, ADO.NET data access, expense CRUD logic.
- **Nazar** (Backend): Debt-simplification engine, chore scheduling logic, validation rules.
- **Solomiia** (QA): Test strategy, unit/integration tests, GitHub Actions CI, bug tracking.

## ⚙️ Repository & Process
- **Repository:** [github.com/ultrukhan/ITMogg](https://github.com/ultrukhan/ITMogg)
- **Architecture:** UI / Business Logic / Data Access / Tests (WPF/WinForms dashboard)
- **Project Management:** GitHub Projects board (Backlog → Done)
- **CI/CD:** GitHub Actions — build & test on every PR
- **Workflow:** Feature branches + PR review before merge to main
- **Logging:** Serilog via `ILogger<T>`, levels Debug → Fatal, daily / errors-only / per-session log files in `%LOCALAPPDATA%\RoomieSync\logs` (see [doc/sprint8/logging.md](doc/sprint8/logging.md))
- **Security & Secrets:** Secrets hygiene and security risk review (see [doc/sprint8/secrets.md](doc/sprint8/secrets.md) and [doc/sprint8/security_review.md](doc/sprint8/security_review.md))
