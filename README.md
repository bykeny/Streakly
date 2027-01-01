# Streakly — .NET 10 AI Engineering Habit, Goal & Journal Platform

Streakly is an end-to-end **.NET 10 AI Engineering** portfolio application for building better habits, hitting measurable goals, and reflecting through journals — powered by **real ML.NET predictive modeling**, **provider-agnostic GenAI (`Microsoft.Extensions.AI`)**, **PostgreSQL + `pgvector` hybrid semantic RAG**, a **streaming tool-calling Habit Coach**, a **live MCP Server (`/mcp`)**, **.NET Aspire**, **OpenTelemetry GenAI telemetry**, **automated AI evaluations**, and **Terraform v4 Azure IaC**.

![Streakly Dashboard](docs/screenshots/dashboard-dark.png)

---

## Screenshots

| Landing Page | Dashboard (Light Mode) |
| :---: | :---: |
| ![Streakly Landing Page](docs/screenshots/landing-dark.png) | ![Streakly Dashboard Light Mode](docs/screenshots/dashboard-light.png) |
| **Goal Completion Forecast** | **Personal Coach** |
| ![Streakly Goal Completion Forecast](docs/screenshots/goal-forecast.png) | ![Streakly Personal Coach](docs/screenshots/coach-dark.png) |

---

## Architecture Overview

```mermaid
flowchart TB
    subgraph Clients["Clients & External Agents"]
        Browser["Web UI (MVC + Dark Mode + Streaming Coach)"]
        ExternalAI["External MCP Clients (Claude, Cursor, VS Code)"]
        RestClients["REST Clients & Scalar UI (/scalar/v1)"]
    end

    subgraph Host["Streakly ASP.NET Core 10 (Aspire ServiceDefaults + OpenTelemetry)"]
        MVC["MVC Controllers + SSE Coach Stream"]
        API["Minimal API /api/v1 + Rate Limiting"]
        MCP["MCP Server /mcp (ModelContextProtocol.AspNetCore)"]
        BG["Background Workers (Embedding Queue + Notification Scheduler)"]

        subgraph AI["AI & Predictive ML Layer"]
            MEAI["Microsoft.Extensions.AI (IChatClient + IEmbeddingGenerator)"]
            Tools["User-Scoped Tools (Human-in-the-Loop Action Cards)"]
            ML["ML.NET 5 (FastTree Skip-Risk + SSA Goal Forecasting)"]
        end
    end

    subgraph Infra["Persistence & Providers"]
        PG["PostgreSQL 17 + pgvector (vector(768))"]
        LLM["Ollama (Local) / OpenAI / Azure OpenAI"]
        Mail["Mailpit (Local) / SMTP (Prod)"]
        OTel["Aspire Dashboard / Azure App Insights"]
    end

    Browser --> MVC
    ExternalAI -->|"Bearer stk_..."| MCP
    RestClients -->|"Cookie / PAT"| API

    MVC --> AI
    API --> AI
    MCP --> AI
    BG --> AI

    MEAI --> Tools
    MEAI --> LLM
    Tools --> PG
    Tools --> ML
    ML --> PG
    BG --> Mail
    Host --> OTel
```

---

## Key Capabilities

### Zero-Friction Live Demo Mode
Click **"Try the interactive demo"** on the landing or login page to sign straight into *Alex Mercer's* pre-seeded **60-day correlated dataset** (6 habits with realistic weekend/mood drop-off patterns, 4 goals with rich progress time-series, and ~30 journal entries ready for semantic vector search).

### Real Predictive ML.NET (`Microsoft.ML` 5.0.1)
- **Habit Skip-Risk Classifier (`FastTree` / `SDCA Logistic Regression`)**: Trains per user on historical behavioral signals (`DayOfWeek`, `IsWeekend`, `Rolling7DayRate`, `Rolling14DayRate`, `CurrentStreak`, `DaysSinceLastMiss`, `RecentAvgMood`, `HabitAgeDays`), computes real holdout **AUC, F1-Score, Accuracy, and Permutation Feature Importance**, and surfaces live risk badges + explanations on Today's Habits.
- **Goal Completion Forecasting (`ForecastBySsa`)**: Runs ML.NET SSA time-series forecasting with 80% confidence intervals (`On Track`, `At Risk`, `Behind Schedule`), falling back gracefully to velocity trends on sparse goals.
- **Model Telemetry Panel**: Collapsible dashboard card displaying live AUC, F1, Accuracy, sample count, and top predictive features.

### Provider-Agnostic GenAI & Hybrid `pgvector` RAG (`Microsoft.Extensions.AI`)
- Switch seamlessly between **free local Ollama** (`qwen2.5:7b` + `nomic-embed-text`), **OpenAI**, **Azure OpenAI**, or **`None`** (offline ML.NET fallback) via `AI:Provider`.
- **Standardized `vector(768)`** schema on PostgreSQL 17 (`pgvector/pgvector:pg17`) with an async bounded `Channel<int>` embedding worker (`JournalEmbeddingWorker`).
- **Hybrid Semantic Search**: Combines `Pgvector.EntityFrameworkCore` `CosineDistance` + keyword matching via **Reciprocal Rank Fusion (RRF)**, strictly isolated by `UserId`.
- **Structured AI Weekly Insights**: Synthesizes deterministic metrics, ML.NET risk alerts, and goal forecasts into strongly typed JSON with **server-validated clickable journal citations** (rejecting hallucinated or cross-user IDs).

### Streaming Agentic AI Habit Coach (`/coach`)
- Token-by-token **Server-Sent Events (SSE)** streaming with live **tool-call pills**.
- Request-scoped `AIFunction` tools bound securely to the authenticated `userId` (`get_today_habits`, `get_habit_risk_scores`, `search_journal_semantically`, `get_goal_forecasts`).
- **Human-in-the-Loop Safety**: Mutating tools (`propose_habit_check_in`, `propose_new_habit`) render interactive **"Confirm"** cards instead of writing directly to the database.
- Persisted conversation history (`CoachConversations` / `CoachMessages`) with inline `[Journal #ID]` citations.

### Streakly MCP Server (`/mcp`) & REST API v1 (`/scalar/v1`)
- **Streamable HTTP MCP Server** (`ModelContextProtocol.AspNetCore`) exposing 7 tools, resource `streakly://dashboard/today`, and prompts (`weekly_review`, `streak_rescue`).
- **SHA-256-Hashed Personal Access Tokens** (`/profile/api-keys`) with scoped permissions (`read`, `write`, `mcp`), expiration, and one-click revocation.
- **Minimal API v1** (`/api/v1/habits`, `/goals`, `/ml/risks`, `/journal/search`, `/insights/weekly`) documented with OpenAPI + **Scalar** at `/scalar/v1` and protected by sliding-window rate limiting (20 req/min/user on AI endpoints).

```json
{
  "mcpServers": {
    "streakly": {
      "url": "http://localhost:5032/mcp",
      "headers": {
        "Authorization": "Bearer stk_YOUR_TOKEN_HERE"
      }
    }
  }
}
```

### Scheduled Notifications & Background Workers
- `NotificationSchedulerService` honors each user's `TimeZone`, `EmailNotifications`, `DailyReminders` (≥18:00 local, highlighting the highest ML.NET skip-risk habit), and `WeeklyReports` (Sunday ≥09:00 local AI digest) with database-persisted deduplication.

### Core Tracking, Security & UX
- Habit tracking with Daily/Weekdays/Weekends/Custom schedules and centralized timezone-safe `StreakCalculator`.
- Measurable goals, interactive Calendar & 366-day Heatmap with JSON/CSV export, and Journal with mood tracking & exact tag filtering.
- Custom ASP.NET Core Identity auth (email confirmation, account lockout, CSRF protection via `meta[name="csrf-token"]`, magic-byte avatar validation) + **Dark Mode** toggle.

---

## Tech Stack

| Layer | Technologies |
|---|---|
| **Runtime & Web** | .NET 10, ASP.NET Core MVC + Minimal APIs, OpenAPI + Scalar |
| **Database & Vectors** | PostgreSQL 17, `pgvector` (`vector(768)`), EF Core 10, Npgsql |
| **ML & AI** | `Microsoft.ML` 5.0.1 (`FastTree`, `TimeSeries` SSA), `Microsoft.Extensions.AI` 11.1.0, `OllamaSharp`, `Azure.AI.OpenAI`, `ModelContextProtocol.AspNetCore` |
| **Observability & Dev** | .NET Aspire (`AppHost` + `ServiceDefaults`), OpenTelemetry (`Streakly.AI` + `Streakly.Metrics`), Azure Application Insights |
| **Testing** | xUnit, FluentAssertions, Moq, `WebApplicationFactory`, `Testcontainers.PostgreSql` (`pgvector`), `Microsoft.Extensions.AI.Evaluation` |
| **Cloud & CI/CD** | Docker (non-root), GitHub Actions (OIDC + immutable SHA deploy), Terraform `azurerm ~> 4.0` (ACA, PostgreSQL Flexible Server + `VECTOR`, Key Vault + Managed Identity, Blob Storage) |

---

## Quick Start

### Option 1: .NET Aspire (Recommended for Local Development)
Spins up PostgreSQL (`pgvector`), Mailpit, Streakly Web, and the **Aspire Dashboard** (live traces, GenAI spans, SQL queries, and custom `Streakly.Metrics` counters):

```bash
dotnet run --project Streakly.AppHost
```

To include local **Ollama** automatically:
```powershell
$env:ASPIRE_ENABLE_OLLAMA = "true"
dotnet run --project Streakly.AppHost
```

### Option 2: Docker Compose (PostgreSQL + Mailpit + Optional Ollama)
```bash
# Core stack (PostgreSQL pgvector + Mailpit UI at http://localhost:8025)
docker compose -f docker-compose.dev.yml up --build

# Include local Ollama container for AI Coach & pgvector semantic search
AI_PROVIDER=Ollama docker compose -f docker-compose.dev.yml --profile ai up --build
```
Open `http://localhost:5032` and click **Try the interactive demo**.

If running Ollama for the first time, pull the default models:
```bash
docker exec -it habitgoal-ollama ollama pull qwen2.5:7b
docker exec -it habitgoal-ollama ollama pull nomic-embed-text
```

### Option 3: Zero-Setup Docker Quick-Start (In-Memory DB)
```bash
docker run -p 8080:8080 bykeny/habit-goal-tracker
```
Open `http://localhost:8080` (data resets when the container stops; ML.NET and Demo Mode work out of the box).

---

## AI Configuration (`appsettings.json` or Environment Variables)

```json
"AI": {
  "Provider": "Ollama", // "None" | "Ollama" | "OpenAI" | "AzureOpenAI"
  "EmbeddingDimensions": 768,
  "Ollama": {
    "Endpoint": "http://localhost:11434",
    "ChatModel": "qwen2.5:7b",
    "EmbeddingModel": "nomic-embed-text"
  }
}
```
Override with environment variables using `__`, e.g. `AI__Provider=OpenAI`, `AI__OpenAI__ApiKey=...`.

---

## Testing & AI Evaluations

```bash
# CI-safe suite: Unit + WebApplicationFactory Integration + Deterministic ML/Agent Evals
dotnet test --configuration Release --filter "Category!=LiveAI&Category!=Docker"

# Real PostgreSQL 17 + pgvector integration test (requires Docker)
dotnet test Tests/HabitGoalTrackerApp.Tests.Integration --filter "Category=Docker"

# Live LLM-as-Judge evaluation (Relevance, Groundedness, Coherence via Ollama)
dotnet test Tests/HabitGoalTrackerApp.Tests.AI --filter "Category=LiveAI"
```

---

## Azure Infrastructure (Terraform v4)

The `terraform/` directory provisions:
- **Azure Resource Group**, **Log Analytics Workspace**, **Application Insights** (wired via `Azure.Monitor.OpenTelemetry.AspNetCore`)
- **Azure Database for PostgreSQL Flexible Server** with `azure.extensions = "VECTOR"` (`pgvector`)
- **Azure Storage Account** (`avatars` private container)
- **Azure Key Vault** + **User-Assigned Managed Identity** (zero plaintext secrets stored in Container App env vars)
- **Azure Container App** (port `8080`, `/health/live` & `/health/ready` probes, scale-to-zero `0–1` replicas)

Required GitHub Actions secrets for automated deployments (OIDC):
- `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`
- `DOCKERHUB_USERNAME`, `DOCKERHUB_PASSWORD`
- `SMTP_USERNAME`, `SMTP_PASSWORD`
- `POSTGRES_ADMIN_PASSWORD`

CI/CD (`ci-docker.yml`) builds, runs Unit + HTTP Integration + AI Eval gates, pushes immutable `:${{ github.sha }}` Docker tags, and deploys that exact SHA to Azure Container Apps only after tests pass. Terraform workflows are path-scoped to `terraform/**`.

---

## Contact

Kanan Ramazanov — kenanramaznov@gmail.com  
MIT License — see [LICENSE](LICENSE).
