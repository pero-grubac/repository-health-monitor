<div align="center">

# 🩺 RepoHealth Monitor

[![CI](https://github.com/pero-grubac/repository-health-monitor/actions/workflows/ci.yml/badge.svg)](https://github.com/pero-grubac/repository-health-monitor/actions/workflows/ci.yml)
![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![C#](https://img.shields.io/badge/C%23-13-239120?logo=csharp&logoColor=white)
![Svelte](https://img.shields.io/badge/Svelte-5-FF3E00?logo=svelte&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-16-4169E1?logo=postgresql&logoColor=white)
![Tailwind CSS](https://img.shields.io/badge/Tailwind_CSS-4-06B6D4?logo=tailwindcss&logoColor=white)
![Docker](https://img.shields.io/badge/Docker-Containerized-2496ED?logo=docker&logoColor=white)
![Backend tests](https://img.shields.io/badge/backend_tests-980_passing-2EA44F?logo=dotnet&logoColor=white)
![Web tests](https://img.shields.io/badge/web_tests-207_passing-2EA44F?logo=vitest&logoColor=white)

**Health scores for every repository on a GitHub account, with a public page, a friends' view and an admin dashboard.**

<img src="readme_assets/demo.gif" alt="RepoHealth Monitor demo: the public page, a friend signing in with a passcode, and the admin dashboard, issues with a suggested fix, analytics and visibility" width="900">

</div>

---

## 📌 Project Overview

**RepoHealth Monitor** scans the repositories of a GitHub account every week and scores each one from 0 to 100: does it have a README, a license, tests, CI/CD, a `.gitignore`, a description, and is anyone still working on it? Failing checks become tracked issues, scores are kept over time, and the admin can turn an issue into a real GitHub issue or a **draft pull request** with a suggested fix.

There are three kinds of visitor:

| Who | How they get in | What they see |
|-----|-----------------|---------------|
| 🌍 **Guest** | Nobody signs in | The repositories the admin made public: score, status and trend |
| 🤝 **Friend** | A time-limited passcode from the admin | Public and friends-only repositories, with every check, open issues and history |
| 🛡️ **Admin** | GitHub sign-in (one allowed account) | Everything, plus scans, rules, visibility, passcodes, reports and fixes |

---

## ✨ Features

- 🔍 **Weekly scans** in the background, plus on demand, with a catch-up scan if the server was asleep when one was due
- 📊 **Health score** from seven weighted checks, with per-repository rule overrides
- 🐞 **Issue tracking**: a failing check opens an issue, a passing one closes it, and nothing is duplicated
- 📝 **GitHub issues** from the app's issues, showing the exact text before anything is posted
- 🔧 **Suggested fixes** from templates (README sections, `.gitignore`, CI workflow, description), opened as a **draft** pull request on a new branch
- 📈 **Analytics and reports**: score trends, status distribution, weekly and monthly reports with CSV export
- 👁️ **Visibility control** per repository (hidden, friends, public). New repositories start hidden, and private ones can never be shared
- 🔐 **Security first**: httpOnly cookies, CSRF protection, rate limits, a strict CSP, and permanent attack tests

### 🩺 Health checks

| Check | Weight | Severity | Passes when |
|-------|-------:|----------|-------------|
| README | 25 | Critical | It exists, is long enough and has the required sections |
| Tests | 20 | Warning | The repository has a test project or test files |
| LICENSE | 15 | Critical | A license file is present |
| CI/CD | 15 | Warning | A CI workflow exists |
| .gitignore | 10 | Warning | It exists and covers the project's language |
| Activity | 10 | Info | There was a commit in the last 180 days |
| Description | 5 | Info | The GitHub description is set |

Weights, severities and the README rules are editable, globally or for one repository. **70+** is passing, **50–69** warning, below **50** critical.

---

## 🛠️ Tech Stack

| Technology | Usage |
|------------|-------|
| ASP.NET Core (.NET 10) | REST API, background scans |
| Entity Framework Core + PostgreSQL | Data, migrations, history |
| Octokit | GitHub API (read, and separate narrowly-scoped writers) |
| Svelte 5 + SvelteKit | Single-page web app (static build) |
| TanStack Query | Data fetching and caching in the web app |
| Tailwind CSS 4 | Styling |
| xUnit + Vitest | Backend and web tests |
| Docker | API image (chiseled, non-root) |
| Serilog | Structured logging |
| GitHub Actions | CI: build, test, audit, image build |

---

## 📁 Repository Structure

```
repository-health-monitor/
├── RepoHealthMonitor.Server/     .NET solution: the API and its tests          → README inside
│   ├── RepoHealthMonitor.Api/
│   ├── RepoHealthMonitor.Api.Tests/
│   └── Dockerfile
├── RepoHealthMonitor.Client/     SvelteKit web app                              → README inside
├── docker-compose.yml            local PostgreSQL
├── render.yaml                   Render Blueprint for the API
└── .github/workflows/ci.yml      CI for this repository
```

- 📘 **[RepoHealthMonitor.Server/README.md](RepoHealthMonitor.Server/README.md)**: configuration, GitHub tokens, scanning, authentication, security and the full API
- 📗 **[RepoHealthMonitor.Client/README.md](RepoHealthMonitor.Client/README.md)**: pages, project structure, and how the web app talks to the API

---

## 🚀 Setup & Run

### Prerequisites
- .NET 10 SDK
- Node.js 22
- Docker (for the local PostgreSQL)

### 1. Clone the repository
```bash
git clone https://github.com/pero-grubac/repository-health-monitor.git
cd repository-health-monitor
```

### 2. Start the database
```bash
docker compose up -d
```

PostgreSQL listens on `127.0.0.1:15432`, on this machine only.

### 3. Start the API
```bash
cd RepoHealthMonitor.Server
dotnet ef database update --project RepoHealthMonitor.Api
dotnet run --project RepoHealthMonitor.Api
```

For a full scan, add a read-only GitHub token first. See [GitHub tokens](RepoHealthMonitor.Server/README.md#-github-tokens).

### 4. Start the web app
```bash
cd RepoHealthMonitor.Client
npm install
npm run dev
```

| Part | Address |
|------|---------|
| Web app | http://localhost:5173 |
| API | http://localhost:5000 (the web app forwards `/api` to it) |

New repositories start hidden. Sign in at `/admin/login` (see [Admin sign-in](RepoHealthMonitor.Server/README.md#admin-sign-in-github)), open **Visibility** and choose who can see each one.

### Tests
```bash
cd RepoHealthMonitor.Server && dotnet test
cd RepoHealthMonitor.Client && npm run check && npm test
```

---

## ☁️ Deployment

Everything runs on free tiers:

| Part | Host | Configuration |
|------|------|---------------|
| Web app | Vercel | [`RepoHealthMonitor.Client/vercel.json`](RepoHealthMonitor.Client/vercel.json) |
| API | Render (Docker) | [`render.yaml`](render.yaml) + [`RepoHealthMonitor.Server/Dockerfile`](RepoHealthMonitor.Server/Dockerfile) |
| Database | Neon (PostgreSQL) | Connection string in Render |
| Weekly wake | GitHub Actions | [`weekly-wake.yml`](.github/workflows/weekly-wake.yml) wakes the API after the Monday scan slot |

The browser only ever talks to the Vercel site: Vercel forwards `/api/*` to Render, so there is no CORS and the session cookie stays first-party.

The free Render service sleeps after 15 minutes without traffic, and the first visit after that waits up to a minute while it starts again. Before the web app renders anything, it asks `/api/auth/me` until the API answers (502, 503, 504 and network errors mean "still waking") and, if that takes longer than 700 ms, shows a *Waking up the server* screen. After 2 minutes it says it is taking longer than usual and offers Retry. The same happens when a tab stays open while the API goes back to sleep: a read that gets a proxy answer instead of the API's waits behind that screen and is sent again, so a session check never reads as signed out. Changes (POST, PUT, DELETE) are never sent twice.

A sleeping API also misses the weekly scan (Monday 08:00 UTC). It runs it as soon as it wakes, and so that this happens even in a week without visitors, a GitHub Actions workflow requests `/api/auth/me` through the site every Monday at 08:30 UTC.

### Steps

1. **Neon**: create a project in **AWS Frankfurt** and copy the **direct** connection string (not the `-pooler` one).
2. **Render**: *New → Blueprint*, pick this repository. Render reads `render.yaml` and asks for the values marked secret:

   | Variable | Value |
   |----------|-------|
   | `AllowedHosts` | The service's host name, e.g. `repohealth-api.onrender.com` |
   | `ConnectionStrings__Default` | `Host=…;Database=…;Username=…;Password=…;SSL Mode=Require` (Npgsql format, from Neon's parts) |
   | `GitHub__Token` | A read-only token for public repositories, with an expiry date |
   | `Auth__GitHub__ClientId` / `Auth__GitHub__ClientSecret` | From a GitHub OAuth App whose callback is `https://<your-site>.vercel.app/api/auth/github/callback` |

   `Auth__Jwt__Secret` is generated by Render. The database schema is created on the first start.
3. **Vercel**: import the repository with **Root Directory** `RepoHealthMonitor.Client`. If Render gave the API a different host name than `repohealth-api.onrender.com`, change it in `vercel.json` first.

The API refuses to start in Production without a connection string, a signing secret, or with `AllowedHosts` set to `*`, and says which one is missing. If a deploy fails to start, Render keeps the previous version running.

---

## 🏗️ Architecture

The browser only ever talks to one address. Vercel serves the web app and forwards `/api/*` to the API on Render, which owns the database and is the only part that talks to GitHub.

```mermaid
flowchart LR
    subgraph Browser
        GUEST[Guest]
        FRIEND[Friend<br/>passcode]
        ADMIN[Admin<br/>GitHub sign-in]
    end
    subgraph Vercel
        WEB[RepoHealthMonitor.Client<br/>static SvelteKit SPA]
    end
    subgraph Render["Render (Docker)"]
        API[RepoHealthMonitor.Api<br/>public · friend · admin endpoints]
        JOBS[Background jobs<br/>weekly scan · hourly privacy check]
    end
    DB[(PostgreSQL<br/>Neon)]
    GH[GitHub API]
    GA[GitHub Actions<br/>weekly wake]

    GUEST --> WEB
    FRIEND --> WEB
    ADMIN --> WEB
    WEB -- "/api/* rewrite<br/>same origin, cookie session" --> API
    API --> DB
    JOBS --> DB
    JOBS -- "read (scan token)" --> GH
    API -. "issues · draft PRs<br/>(separate tokens)" .-> GH
    GA -. "Mondays 08:30 UTC" .-> WEB
```

### How a scan works

```mermaid
sequenceDiagram
    autonumber
    participant S as ScanScheduler
    participant C as ScanCoordinator
    participant GH as GitHub
    participant K as Checkers
    participant DB as PostgreSQL

    S->>C: weekly slot, catch-up after downtime, or "Run scan"
    Note over C: one scan at a time (lock)
    C->>DB: ScanRun (Running)
    C->>GH: list repositories, mark private ones admin-only
    loop every tracked repository
        C->>GH: README, LICENSE, file tree, last commit, .gitignore
        C->>K: seven pure checks
        K-->>C: 0..1 per check
        Note over C: weights from the rules give a 0–100 score
        C->>DB: ScanResult, CheckResults, issues opened / closed
    end
    C->>DB: ScanRun (Completed)
```

---

## 🧭 Design Decisions

- **Same origin.** The web app and the API share one address (Vercel rewrite in production, Vite proxy locally), so cookies stay first-party and there is no CORS to get wrong.
- **One session mechanism.** A signed JWT in an httpOnly, `SameSite=Strict` cookie, with roles `friend` and `admin`. Never a token in a URL or in JavaScript.
- **Checkers are pure functions.** Repository data is fetched once per scan, each checker returns a 0–1 ratio, and the weights live in the rules, so checks are trivial to test and weights stay configurable.
- **Hidden by default.** New repositories start hidden; forks and archived repositories start untracked; private repositories are admin-only, enforced in four separate places down to a database constraint.
- **The token is the real boundary.** Three separate GitHub tokens (read, issues, fixes), each with the least it needs, so a leaked scan token cannot write anything.
- **Scans never run inside a request.** Starting one returns `202` and the run is polled, with a lock so two scans never overlap.
