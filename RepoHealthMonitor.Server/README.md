<div align="center">

# 🩺 RepoHealth Monitor API

![ASP.NET Core](https://img.shields.io/badge/ASP.NET_Core-Web_API-512BD4?logo=dotnet&logoColor=white)
![C#](https://img.shields.io/badge/C%23-.NET_10-239120?logo=csharp&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-Database-4169E1?logo=postgresql&logoColor=white)
![Entity Framework](https://img.shields.io/badge/Entity_Framework-Core-512BD4?logo=dotnet&logoColor=white)
![Octokit](https://img.shields.io/badge/Octokit-GitHub_API-181717?logo=github&logoColor=white)
![Docker](https://img.shields.io/badge/Docker-Containerized-2496ED?logo=docker&logoColor=white)
![Tests](https://img.shields.io/badge/tests-980_passing-2EA44F?logo=dotnet&logoColor=white)

</div>

---

## 📌 Project Overview

**RepoHealthMonitor.Api** is the backend of [RepoHealth Monitor](../README.md). It reads a GitHub account's repositories, runs seven health checks on each, stores the scores, issues and history in PostgreSQL, and serves them to three audiences (guest, friend, admin) behind cookie sessions. It can also write to GitHub, but only through separate, narrowly-scoped tokens: to create issues and to open **draft** pull requests with suggested fixes.

The web app is in [`../RepoHealthMonitor.Client`](../RepoHealthMonitor.Client/README.md).

---

## ✨ Features

- 🔍 **Scanner**: weekly background scans, manual scans (`202` + polling), one at a time, catch-up after downtime, crash cleanup at start-up
- 🧮 **Scoring**: seven pure, independently tested checkers, weighted by editable rules (global plus per-repository overrides)
- 🐞 **Issues**: one open issue per repository + check + problem, closed automatically when fixed, can be ignored
- 📝 **GitHub issues** and 🔧 **draft pull requests** with template-based fixes, at most once per issue
- 📈 **Analytics and reports** (weekly, monthly, CSV export)
- 🔐 **Three audiences** with JWT cookie sessions, GitHub OAuth for the admin, hashed passcodes for friends
- 🛡️ **Hardened**: CSRF protection, rate limits, body size limits, strict security headers, and attack tests for every route

---

## 🛠️ Tech Stack

| Technology | Usage |
|------------|-------|
| ASP.NET Core (.NET 10) | REST API, hosted background services |
| Entity Framework Core 10 + Npgsql | ORM and migrations for PostgreSQL |
| Octokit | GitHub API client |
| JWT Bearer (in httpOnly cookies) | Sessions for friends and the admin |
| Serilog | Structured logging to the console |
| xUnit + `WebApplicationFactory` | Unit, integration and security tests |
| Docker (chiseled .NET image) | Production image, non-root, no shell |

---

## 🚀 Setup & Run

Every `dotnet` command below runs from this folder (`RepoHealthMonitor.Server`).

### Prerequisites
- .NET 10 SDK
- Docker (for the local PostgreSQL in [`../docker-compose.yml`](../docker-compose.yml))

### 1. Start the database
```bash
docker compose -f ../docker-compose.yml up -d
```

### 2. Create the schema
```bash
dotnet tool restore
dotnet ef database update --project RepoHealthMonitor.Api
```

### 3. Add a GitHub token (recommended)
```bash
dotnet user-secrets set "GitHub:Token" "<token>" --project RepoHealthMonitor.Api
```

See [GitHub tokens](#-github-tokens) for what the token should be allowed to do.

### 4. Run
```bash
dotnet run --project RepoHealthMonitor.Api
```

The API is on http://localhost:5000. In Development a random signing key is generated at start-up, so no secret is needed, and sessions reset when the API restarts.

### Tests
```bash
dotnet test
```

### Run the production image locally
```bash
docker build -t repohealth-api .
docker run --rm -p 8080:8080 \
  -e "ConnectionStrings__Default=Host=host.docker.internal;Port=15432;Database=repohealth;Username=repohealth;Password=dev123" \
  -e "AllowedHosts=localhost" \
  -e "Auth__Jwt__Secret=$(openssl rand -base64 48)" \
  -e "Database__MigrateOnStartup=true" \
  repohealth-api
```

---

## ⚙️ Configuration

Settings come from `appsettings.json`, then user secrets (Development), then environment variables. In an environment variable, `:` becomes `__` (`Auth:Jwt:Secret` → `Auth__Jwt__Secret`).

| Setting | Default | Meaning |
|---------|---------|---------|
| `ConnectionStrings:Default` | Local database in Development | PostgreSQL connection string, Npgsql format. **Required in Production** |
| `AllowedHosts` | `*` | Host names the API answers to. **Must not be `*` in Production** |
| `Auth:Jwt:Secret` | Random in Development | Session signing key, at least 32 random characters. **Required outside Development** |
| `Database:MigrateOnStartup` | `false` | Apply pending migrations before the API starts. On in `render.yaml` |
| `Proxy:ForwardLimit` | `1` | Proxies in front of the API: `1` for Render alone, `2` for Vercel → Render |
| `GitHub:Username` | `pero-grubac` | The account whose repositories are monitored |
| `GitHub:Token` | none | Read-only scan token |
| `GitHub:IncludePrivate` | `false` | Also monitor private repositories (admin-only) |
| `GitHub:IssuesToken` | none | Turns on creating GitHub issues |
| `GitHub:FixesToken` | none | Turns on opening draft pull requests |
| `Auth:GitHub:ClientId` / `ClientSecret` | none | GitHub OAuth App for the admin sign-in |
| `Auth:GitHub:AllowedUserId` | `93200501` | The numeric GitHub user id that may sign in as admin |
| `Auth:AdminSessionHours` | `8` | Admin session lifetime (1–720) |
| `Scanner:*` | see [Scanning](#-scanning) | Schedule |

**Production start-up check.** With `ASPNETCORE_ENVIRONMENT=Production` (set in the Docker image), the API refuses to start without a connection string or a signing secret, or with `AllowedHosts` set to `*`, and the error names every missing setting.

---

## 🔑 GitHub tokens

Three separate fine-grained tokens, each with the least it needs. Only the first one is needed to run the app.

| Token | Setting | Permissions | Turns on |
|-------|---------|-------------|----------|
| Scan | `GitHub:Token` | Public repositories, read-only (no extra permissions) | Scanning without GitHub's 60 requests/hour limit |
| Issues | `GitHub:IssuesToken` | **Issues** read and write, on the repositories you pick | **Create GitHub issue** |
| Fixes | `GitHub:FixesToken` | **Contents** and **Pull requests** read and write, **not** Workflows | **Open draft pull request** |

Store each one with `dotnet user-secrets set "<setting>" "<token>" --project RepoHealthMonitor.Api`, or as an environment variable when deployed (`GitHub__Token`, `GitHub__IssuesToken`, `GitHub__FixesToken`). A leaked scan token cannot write anything.

### Private repositories

Off by default. To monitor your private repositories too, give the scan token read access to them (**Metadata** and **Contents**, read-only; nothing else) and set `GitHub:IncludePrivate` to `true`. The app refuses to start with `IncludePrivate` on and no token. Only repositories you own are listed.

A private repository is **for the admin alone**, enforced in four independent places, so no single mistake can expose one:

1. **Sync**: a repository that is private on GitHub is forced out of every audience each time it is synced. Its description is not stored.
2. **Sharing**: the admin API refuses (`400`, nothing changed) to make a private repository public or friends-only. The Visibility page shows a lock instead.
3. **Reading**: every guest and friend query excludes private repositories, whatever their flags say.
4. **Database**: a check constraint (`CK_Repositories_PrivateIsNeverShared`) makes a shared private repository impossible to store.

GitHub is asked what is private at the start of every scan and once an hour in between (`Scanner:SyncEveryMinutes`, `0` turns it off).

### Creating GitHub issues

With the issues token set, each open issue gets a **Create GitHub issue** button. It shows the exact title and description that will be posted, editable, and **Reset to the default text** brings the original back. The default text holds what the check found, its code and severity, the date it was first found and the suggested fix, never scores. GitHub's limits apply: 256 characters for the title, 65,536 for the description.

An app issue creates at most one GitHub issue: clicking twice, or from two tabs, returns the same one. The two are not kept in sync afterwards, so close the GitHub issue yourself once the problem is fixed.

### Suggested fixes and draft pull requests

For a failing check the app can suggest the fix, from plain templates (no AI):

| Problem | The suggestion |
|---------|----------------|
| README missing, or sections missing | A README skeleton, or only the missing required sections (added to the end) |
| `.gitignore` missing or bare | One for the project's language, or only the patterns it lacks |
| No CI/CD | A GitHub Actions workflow for .NET, Node, Python, Java, Go, Rust or Flutter/Dart. **Shown to copy, never committed** |
| No description | The README's first sentence, to copy |

There is no suggestion where guessing would be wrong (a license, tests, a stale repository). Every suggestion is worked out from the repository as it is on GitHub now, and each one is tested against the real checker: applying it makes that check pass.

With the fixes token set, **Open draft pull request** sends the suggestion, and it can only ever do one thing:

1. **A new branch, never an existing one** (`repohealth/fix-<check>`). The default branch is never written to.
2. **A draft**, so it cannot be merged by accident.
3. **No merge code exists.** The writer has one method, "open a draft". Tests check that no request merges, updates or deletes.
4. **Only suggested files, only added**, keeping each file's content and line endings as they were.
5. **At most one per issue**, and nothing is opened if the repository changed since you looked.
6. **Never anything under `.github/`**, including `..`, `\` and case tricks, because a workflow runs with the repository's secrets.
7. **The token is the real boundary**: limited to the repositories you pick, without the Workflows permission.

### Ignoring issues

**Ignore** hides an issue from every list and count. It stays open underneath, so a scan does not open a second one, and **Stop ignoring** brings it back. Ignoring does not change the score; to stop a check counting for one repository, switch it off for that repository under **Rules**. A repository that is not scanned has its issues hidden (not closed) until scanning is turned on again.

---

## 🔍 Scanning

Scans run in the background, one at a time. `POST /api/admin/scans` returns `202` with a run id (or `409` if one is running); poll the run for progress.

| Setting | Default | Meaning |
|---------|---------|---------|
| `Scanner:Enabled` | `true` | Master switch for the scheduler (manual scans still work) |
| `Scanner:WeeklyDay` / `WeeklyHourUtc` | `Monday` / `8` | Weekly scheduled scan |
| `Scanner:CatchUpOnStartup` | `true` (off in Development) | Scan at start-up if no scan completed since the last weekly slot, or in the last `StaleAfterDays` |
| `Scanner:StaleAfterDays` | `7` | Age after which the data counts as stale |
| `Scanner:SyncEveryMinutes` | `60` | Privacy check between scans, `0` turns it off |

At start-up, scans left `Running` by a crash are marked failed. The lock is per process, so run a single instance.

---

## 🔐 Authentication

Guests need no login. Friends and the admin get the same kind of session:

- A signed JWT in an **httpOnly, SameSite=Strict, Secure** cookie (`rh_session`). Scripts cannot read it, it is never in a URL, and an `Authorization` header is ignored.
- Roles `friend` and `admin`, enforced by the policies `Friend` (friend or admin) and `Admin`. Any route without an explicit policy requires a signed-in user.
- **Signing out ends every admin session.** Admin tokens carry a session version kept in the database; signing out raises it.
- Friend sessions are checked against the passcode table on every request, so revoking a passcode ends live sessions at once.
- Every state-changing request under `/api` must carry an `X-Requested-With` header (CSRF protection).
- `GET /api/auth/me` tells the web app who it is; `POST /api/auth/logout` ends the session.
- Errors, including `401` and `403`, are `application/problem+json`, and unhandled exceptions never leak details.

### Admin sign-in (GitHub)

`GET /api/auth/github/login` sends the browser to GitHub, and `GET /api/auth/github/callback` creates the admin session. It uses the OAuth authorization code flow with a random `state` and a PKCE verifier in a signed, single-use, 10-minute cookie; **the numeric GitHub user id** decides who is admin, so a re-registered username gets nothing; no scopes are requested, and the GitHub access token is discarded after reading the user id.

**Setting it up locally:** create an OAuth App at *github.com/settings/developers* with Homepage URL `http://localhost:5173` and callback URL `http://localhost:5173/api/auth/github/callback`, then:

```bash
dotnet user-secrets set "Auth:GitHub:ClientId" "<client id>" --project RepoHealthMonitor.Api
dotnet user-secrets set "Auth:GitHub:ClientSecret" "<client secret>" --project RepoHealthMonitor.Api
```

When deployed, use a second OAuth App whose callback is the public site's `/api/auth/github/callback`. Without credentials the app still runs, logs a warning, and the sign-in page says sign-in is not set up.

### Friend passcodes

The admin creates a passcode with a label and a lifetime in hours (1 to 720). It looks like `K7QM-2XPD-9RTA-4WNC`: 16 characters (about 79 bits) without look-alike letters, typed forgivingly. Only its SHA-256 is stored, and the code is shown **once**.

Wrong, malformed, expired and revoked codes all produce the identical `401`. Redeeming is rate limited per client address (default 5 per minute, successful attempts included) plus a site-wide total, and answers `429` with `Retry-After`. Because the limit is per address, `Proxy:ForwardLimit` must match the proxies in front of the API: too low and everyone shares one address, too high and a client can choose its own.

---

## 🛡️ Security

The attacks below are permanent tests in [`RepoHealthMonitor.Api.Tests/Security/`](RepoHealthMonitor.Api.Tests/Security), and were also run by hand against a live API and PostgreSQL.

| Attack | What happens |
|--------|--------------|
| Merge to `main`, push, delete a branch, edit a pull request | No code or route exists for any of it; source-scan tests fail the build if one appears |
| Trigger or plant a workflow | Nothing under `.github/` is ever written |
| Call an admin route as a guest or friend, with a forged, expired, `alg: none`, wrong-key or wrong-audience token | `401`/`403`. A test walks **every route** as each kind of visitor, so an unprotected new route fails the build |
| Steal a session cookie | httpOnly, Secure, SameSite=Strict, never in a URL; sign-out kills every admin session |
| CSRF | Every unsafe request needs `X-Requested-With`, and cookies are SameSite=Strict |
| Read a hidden or private repository as a guest | The answer is byte-for-byte the same as for one that does not exist |
| Guess passcodes | Per-address and site-wide limits; about 79 bits of randomness, stored only as a hash |
| Huge, malformed or hostile input | Bodies are capped (16 KB when not signed in), errors name no internal type, regexes have time limits |
| Find secrets in a response | Five planted secrets, every route read as every visitor: none appears |
| Framing, sniffing, injected script | `X-Frame-Options`, `nosniff`, `Referrer-Policy` and a strict CSP on every response |

**Left to you when deploying:** keep the three GitHub tokens separate (the fixes token without **Workflows**), add a branch ruleset on `main` requiring pull requests, keep every secret in the host's secret store, set `Proxy:ForwardLimit` and `AllowedHosts` correctly, and never expose the development database, whose password is a well-known one.

---

## ☁️ Deployment (Render)

The API ships as a Docker image ([`Dockerfile`](Dockerfile)), built from this folder only, so the web app never enters the image. The runtime image is the **chiseled** .NET image: no shell, no package manager, running as a non-root user.

[`../render.yaml`](../render.yaml) describes the Render service: the free plan in Frankfurt, health check on `/health`, migrations on start-up, `Proxy:ForwardLimit` = 2, and a generated signing secret. The step-by-step setup is under **Deployment** in the [main README](../README.md).

Good to know:

- **Use Neon's direct connection string**, not the `-pooler` one. Migrations need a normal session, and the API keeps only a few connections open.
- **On the very first start**, against an empty database, EF Core logs two `Failed executing DbCommand` errors for `__EFMigrationsHistory` before creating it. That is expected and happens only once.
- **The health check** (`/health`) answers without touching the database, so Render's checks never wake Neon. It is outside `/api`, so Vercel does not forward it: the web app's waking screen asks `/api/auth/me` instead.
- **A failed start** (missing setting, failed migration) stops the new version, and Render keeps the previous one running.
- **Invariant globalization** is on in the project, because the chiseled image has no ICU. Tests run the same way, so nothing culture-specific can work locally and fail in production.

---

## 📚 API Reference

### Public (no login)

| Endpoint | Returns |
|----------|---------|
| `GET /api/public/repos` | `{ summary, repos }`: totals, average score, and one card per visible repo (name, description, language, link, score, status, last scan), best first |
| `GET /api/public/repos/{id}` | `{ repo, history }`: the same card plus the last 12 scores, for a trend chart |

Visible means public **and** tracked. Hidden and nonexistent repos return an identical `404`. Responses are cacheable for 5 minutes.

### Friend (friend or admin session)

| Endpoint | Returns |
|----------|---------|
| `GET /api/friend/repos` | Like the public list, plus open-issue counts |
| `GET /api/friend/repos/{id}` | `{ repo, checks, openIssues, recentlyClosed, history }` |

Friends see repos that are public **or** friends-only, and tracked. They never receive visibility flags, GitHub ids, rules or passcode data, and responses are `no-store`.

### Admin (admin session only)

Never cached. State-changing calls also need `X-Requested-With`.

| Endpoint | Returns |
|----------|---------|
| `GET /api/admin/repos` | **Every** repo with visibility flags, score, change since the previous scan, and open issues |
| `GET /api/admin/repos/{id}` | The repo plus its latest checks, open issues, the 20 most recently fixed, and the last 26 scores |
| `PUT /api/admin/repos/{id}/visibility` | `{ audience?: Hidden \| Friends \| Public, isTracked? }` for one repo |
| `PUT /api/admin/repos/visibility` | The same for many repos at once (`{ ids, audience?, isTracked? }`), all or nothing |
| `POST /api/admin/scans` | Starts a scan: `202` with `{ runId }`, or `409` if one is running |
| `GET /api/admin/scans?limit=` | Recent runs (default 30, max 100) with average score and change |
| `GET /api/admin/scans/{id}` | One run with per-repo results (also how to poll a running scan) |
| `GET /api/admin/issues` | Paged issues. Filters: `state` (`open`, `ignored`, `closed`, `all`), `repoId`, `severity`, `check`, `page`, `pageSize` (max 100) |
| `PUT /api/admin/issues/{id}/ignored` | `{ ignored: true \| false }`. A fixed issue cannot be ignored (`409`) |
| `GET /api/admin/issues/{id}/github/draft` | The default `{ title, body }` for a GitHub issue. Sends nothing |
| `POST /api/admin/issues/{id}/github` | Creates the GitHub issue, at most once. Optional `{ title?, body? }`. `400` not set up or invalid, `409` already fixed, `502` GitHub refused |
| `GET /api/admin/issues/{id}/fix` | The suggested fix: exact files, a description, and pull request text. Read-only |
| `POST /api/admin/issues/{id}/fix/pull-request` | Opens the fix as a **draft** pull request. Optional `{ title?, body?, files? }`, only suggested paths. At most once |
| `GET /api/admin/analytics?days=` | Score trend, status distribution, issues opened and closed, most improved repo (7–365 days, default 56) |
| `GET /api/admin/checks` | The checks the scanner runs, with default weight and severity |
| `GET /api/admin/rules` · `PUT /api/admin/rules` | The default rules; `PUT` replaces them (`400` naming the problem if invalid) |
| `GET/PUT/DELETE /api/admin/rules/repos/{id}` | One repo's own rules; `DELETE` returns it to the defaults |
| `GET/POST/DELETE /api/admin/passcodes` | Friend passcodes (`POST { label, hours }` returns the code once) |
| `GET /api/admin/reports?period=&date=` | A weekly or monthly report (UTC) |
| `GET /api/admin/reports/export.csv?period=&date=` | The report's per-repo rows as CSV, with formula injection neutralised |

### Sessions

| Endpoint | Who | What |
|----------|-----|------|
| `POST /api/friend/session` `{ code }` | anyone | Redeem a passcode for a friend session |
| `GET /api/auth/github/login` | anyone | Start the admin sign-in |
| `GET /api/auth/me` | anyone | `guest`, `friend` or `admin` |
| `POST /api/auth/logout` | signed in | End the session (every admin session) |
| `GET /health` | anyone | `{ "status": "ok" }`, without touching the database |

Nonsense queries (`state=foo`, `pageSize=500`, `days=3`) are `400` problem responses, never `500`. There is no development back door: to try the API from curl, sign in through the web app and use its cookie.

---

## 📁 Project Structure

```
RepoHealthMonitor.Server/
├── RepoHealthMonitor.slnx
├── Dockerfile, .dockerignore      production image (build context is this folder)
├── RepoHealthMonitor.Api/
│   ├── Checkers/      one class per health check, each a pure function: repository data in, a 0..1 score out
│   ├── Services/      scanner and schedulers, scoring, rules, issues, reports, visibility
│   ├── Fixes/         suggested-fix templates and the pull request service
│   ├── GitHub/        the Octokit wrapper and the two writers; nothing else talks to GitHub
│   ├── Auth/          sessions, cookies, CSRF, rate limits, security headers
│   ├── Controllers/   Public/, Friend/, Admin/, Auth/: one folder per audience
│   ├── Models/, Data/ EF Core entities and AppDbContext
│   └── Migrations/
└── RepoHealthMonitor.Api.Tests/   xUnit: unit, integration (real app, in-memory database) and Security/ tests
```

---

## 🏗️ Architecture

### Components

```mermaid
flowchart TD
    SS[ScanScheduler<br/>weekly · catch-up]
    AD[Admin controllers]
    PF[Public and Friend controllers]
    RS[RepositorySyncScheduler<br/>hourly privacy check]

    SS --> SC
    AD -- "Run scan" --> SC
    SC[ScanCoordinator<br/>one scan at a time] --> SV[ScannerService]
    SV --> CH[7 checkers<br/>pure functions] --> CALC[ScoreCalculator] --> IT[IssueTracker]

    subgraph GH["GitHub layer"]
        RD[Read client<br/>scan token]
        IW[Issue writer<br/>issues token]
        FW[Fix writer<br/>drafts only]
    end
    SV --> RD
    RS --> RD
    AD --> IW
    AD --> FW

    DB[(PostgreSQL)]
    IT --> DB
    RS --> DB
    AD --> DB
    PF --> DB
```

Everything that can talk to GitHub lives in `GitHub/`, and only the read client is used by the scanner.

### Admin sign-in

```mermaid
sequenceDiagram
    autonumber
    participant B as Browser
    participant API as RepoHealthMonitor.Api
    participant GH as github.com

    B->>API: GET /api/auth/github/login
    API-->>B: 302 to GitHub + signed rh_oauth cookie (state, PKCE verifier, 10 min)
    B->>GH: authorize (no scopes requested)
    GH-->>B: 302 to /api/auth/github/callback?code&state
    B->>API: callback + rh_oauth cookie
    Note over API: state must match, cookie single-use
    API->>GH: exchange code (PKCE), read the numeric user id
    Note over API: GitHub token discarded
    alt user id is the allowed admin
        API-->>B: rh_session cookie (httpOnly, SameSite=Strict), 302 to /admin
    else anyone else
        API-->>B: 302 to /admin/login?error=…
    end
```

### Data model

```mermaid
erDiagram
    REPOSITORY ||--o{ SCAN_RESULT : "scored in"
    SCAN_RUN ||--o{ SCAN_RESULT : "contains"
    SCAN_RESULT ||--o{ CHECK_RESULT : "has"
    REPOSITORY ||--o{ ISSUE : "has"
    REPOSITORY ||--o| RULE_CONFIG : "may override"

    REPOSITORY {
        int Id
        long GitHubId "unique"
        string Name
        string Language
        bool IsPrivate "never shared (check constraint)"
        bool IsTracked
        bool IsPublic
        bool IsFriendVisible
        int LatestScore
        timestamptz LastScannedAt
    }
    SCAN_RUN {
        int Id
        string TriggerType "Scheduled|Manual"
        string Status "Running|Completed|Failed"
        timestamptz StartedAt
        timestamptz FinishedAt
        int RepositoriesScanned
        string ErrorMessage
    }
    SCAN_RESULT {
        int Id
        int ScanRunId
        int RepositoryId
        int HealthScore "0-100"
        timestamptz ScannedAt
    }
    CHECK_RESULT {
        int Id
        int ScanResultId
        string CheckerKey
        string Code
        bool Passed
        int Score
        int MaxScore
        string Severity "Info|Warning|Critical"
        string Message
    }
    ISSUE {
        int Id
        int RepositoryId
        string CheckerKey
        string Code "one open per repo + checker + code"
        string Severity
        string Title
        timestamptz OpenedAt
        timestamptz ClosedAt
        timestamptz IgnoredAt
        int GitHubIssueNumber
        int PullRequestNumber
    }
    RULE_CONFIG {
        int Id
        int RepositoryId "null = global rules"
        int MinReadmeLength
        int InactiveAfterDays
        text_array RequiredReadmeSections
        jsonb Checks "enabled, weight, severity per check"
    }
    PASSCODE {
        int Id
        string Label
        string CodeHash "SHA-256, code shown once"
        timestamptz ExpiresAt
        timestamptz RevokedAt
        int RedeemCount
    }
    SECURITY_STATE {
        int Id
        int AdminSessionVersion "raised on sign-out"
    }
```

`Passcode` and `SecurityState` stand alone: a friend session points at its passcode by id inside the token, and every admin token carries the session version it was issued under.
