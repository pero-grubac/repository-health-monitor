# RepoHealth Monitor

![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![C#](https://img.shields.io/badge/C%23-13-239120?logo=csharp&logoColor=white)
![Svelte](https://img.shields.io/badge/Svelte-5-FF3E00?logo=svelte&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-16-4169E1?logo=postgresql&logoColor=white)
![Tailwind CSS](https://img.shields.io/badge/Tailwind_CSS-4-06B6D4?logo=tailwindcss&logoColor=white)
![Tests](https://img.shields.io/badge/backend_tests-964_passing-2EA44F?logo=checkmarx&logoColor=white)
![Tests](https://img.shields.io/badge/web_tests-207_passing-2EA44F?logo=vitest&logoColor=white)

Scans a GitHub account's repositories, scores their health (README, LICENSE, tests, CI/CD, ...), tracks issues and history over time, and shows the results in a dashboard with three access levels: a public page for anyone, a passcode for friends, and a GitHub-login admin who manages it all and can open draft pull requests with suggested fixes.

## Architecture

```
 ┌── GitHub ──────────────────────────────────┐
 │ your repositories: README, LICENSE, CI,    │
 │ tests, .gitignore, issues, pull requests   │
 └────────────────────────────────────────────┘
                    │ read (Octokit)     ▲
                    │                    │ create issues, open draft PRs
                    ▼                    │ (separate, narrowly-scoped tokens)
 ┌── RepoHealthMonitor.Server ────────────────────────────────────┐
 │ RepoHealthMonitor.Api (ASP.NET Core)                           │
 │                                                                │
 │  ScanScheduler → checkers → ScoreCalculator → PostgreSQL       │
 │  RepositorySyncScheduler → hourly privacy check                │
 │  Controllers: public / friend / admin, behind JWT cookies      │
 └────────────────────────────────────────────────────────────────┘
                              │ HTTPS, same-origin (/api rewrite)
               ┌── RepoHealthMonitor.Client ────┐
               │ SvelteKit SPA (Tailwind)       │
               │ guest · friend · admin         │
               └────────────────────────────────┘
```

## Project structure

```
RepoHealthMonitor/
├── RepoHealthMonitor.Server/          .NET solution — opening it shows no web files
│   ├── RepoHealthMonitor.slnx
│   ├── RepoHealthMonitor.Api/         ASP.NET Core (.NET 10) API, EF Core + PostgreSQL, Octokit
│   └── RepoHealthMonitor.Api.Tests/   xUnit tests
├── RepoHealthMonitor.Client/          SvelteKit SPA, Tailwind — plain Node project, no .NET files
└── docker-compose.yml                 local PostgreSQL, shared by both, so it stays at the top
```

Open `RepoHealthMonitor.Server` in your C# editor and `RepoHealthMonitor.Client` in your web editor, or the top folder to see both.

## Application structure

**`RepoHealthMonitor.Api`**, by folder:

```
RepoHealthMonitor.Api/
├── Checkers/      one class per health check (README, LICENSE, tests, CI/CD, .gitignore, activity, description);
│                  each a pure function: repository data in, a 0..1 score out
├── Services/      the scanner (ScanScheduler, ScanCoordinator, ScannerService, ScoreCalculator), the hourly
│                  privacy check (RepositorySyncScheduler), rules, reports, issue tracking
├── Fixes/         suggested-fix templates (README, .gitignore, CI, description) and the pull-request writer
├── GitHub/        the Octokit wrapper and the two GitHub writers — everything that can talk to GitHub lives
│                  here, nowhere else
├── Auth/          JWT sessions, cookies, CSRF, rate limits, security headers, admin session revocation
├── Controllers/   Public/, Friend/, Admin/, Auth/ — one folder per audience, so what a controller may
│                  return is obvious from where it sits
└── Models/, Data/ EF Core entities and AppDbContext; migrations under Migrations/
```

**`RepoHealthMonitor.Client`**, a SvelteKit SPA with a route group per audience: `(public)` for guests, `friends/(app)` behind a friend session (passcode entry at `friends/login`), and `admin/(app)` behind the admin session (`admin/login`). The guards in the `(app)` layouts are a convenience; the API enforces access regardless. `src/lib/api` is the typed client (mirrors the API DTOs), `src/lib/components` the shared UI, and the pure logic (`format.ts`, `fixes.ts`, …) is unit-tested with Vitest. Data fetching uses TanStack Query. The dev server proxies `/api` to the API, so the browser only ever talks to one origin.

## Run locally

```bash
docker compose up -d                                   # PostgreSQL on :15432 (from the top folder)
cd RepoHealthMonitor.Server
dotnet ef database update --project RepoHealthMonitor.Api
dotnet run --project RepoHealthMonitor.Api             # API on http://localhost:5000
# in a second terminal
cd RepoHealthMonitor.Client && npm install && npm run dev  # Web on http://localhost:5173 (proxies /api to :5000)
```

Tests: `dotnet test` (in `RepoHealthMonitor.Server`). Web: `npm run check && npm test` (in `RepoHealthMonitor.Client`).

Every `dotnet` command in this README, including `dotnet user-secrets`, is run from `RepoHealthMonitor.Server`.

Open http://localhost:5173. Guests only see repos the admin made public. New repos start hidden: sign in at `/admin/login`, open **Visibility** and choose who can see each one.

## Decisions (changes from the v4 PDFs)

- **Svelte 5 + SvelteKit** (`adapter-static`, SPA mode, `ssr = false`) instead of Vite + React.
- **.NET 10** (current LTS) instead of .NET 8.
- **Access levels**: guest (public repos, score and status only), friend (time-limited passcode; check breakdowns, history, issues), admin (GitHub OAuth, checked by numeric user id; everything, plus passcode and rule management). One JWT mechanism with roles, delivered in httpOnly cookies. No token in URLs.
- **Same origin**: Vercel rewrites `/api/*` to the API, so there is no CORS and cookies stay first-party. The Vite dev server proxies `/api` the same way.
- **Scope**: your public repositories, plus your private ones if you turn `GitHub:IncludePrivate` on (see below). Forks and archived repos start untracked. New repos start hidden (`IsPublic = false`, `IsFriendVisible = false`) until the admin opts in.
- **Issues**: internal records first (`Issue` table, one open issue per repo + checker + code). `GitHubIssueNumber` is reserved for mirroring to real GitHub issues later.
- **Rules**: one global `RuleConfig` (`RepositoryId = null`) plus optional per-repo overrides. Per-checker enabled, weight and severity live in the `Checks` jsonb column. No project-type profiles for now.
- **Checkers are pure and synchronous.** Repo data is fetched once per scan, each checker returns a 0..1 ratio, and `ScoreCalculator` applies the configured weight. This keeps weights configurable and checkers trivial to test.
- **Scans run in the background** (202 + status polling), never inside the request, with a lock so two scans cannot overlap.
- **Score status**: 70+ passing, 50-69 warning, below 50 critical.

## Status

Progress is tracked in [PLAN.md](PLAN.md).

## GitHub token

Without a token GitHub allows 60 requests per hour, which is not enough for a scan of ~30 repos. Create a fine-grained token with **public repositories (read-only)** and no extra permissions, then store it outside the repo:

```bash
dotnet user-secrets set "GitHub:Token" "<token>" --project RepoHealthMonitor.Api
```

When deployed, set the `GitHub__Token` environment variable instead. The monitored account is `GitHub:Username` in `appsettings.json`.

### Private repositories

Off by default. To monitor your private repositories too, create a fine-grained token that can read them (**Repository access: all repositories** or the ones you pick, with read-only **Metadata** and **Contents**; nothing else), store it as above, and set `GitHub:IncludePrivate` to `true` (`GitHub__IncludePrivate` when deployed). The app refuses to start with `IncludePrivate` on and no token. Only repositories you own are listed.

A private repository is **for the admin alone**, and this is enforced in four independent places, so no single mistake can expose one:

1. **Sync**: a repository that is private on GitHub is forced out of every audience each time it is synced, including one that was public a moment ago. Its description is not stored.
2. **Sharing**: the admin API refuses (`400`, nothing changed) to make a private repository public or friends-only, one at a time or in bulk. The Visibility page shows a lock instead of the audience picker.
3. **Reading**: every guest and friend query excludes private repositories, whatever their flags say.
4. **Database**: a check constraint (`CK_Repositories_PrivateIsNeverShared`) makes a private repository that is also shared impossible to store.

One thing to know: GitHub is asked what is private at the start of every scan and once an hour in between (`Scanner:SyncEveryMinutes`, `0` turns it off). If you turn a shared repository private on GitHub, it is taken off every audience within the hour; run a scan straight afterwards to pull it at once.

### Creating GitHub issues

The **Issues** page can turn one of the app's issues into a real issue on the repository's GitHub page. It is off until you give it its own token, kept apart from the scan token so the scanner itself can never write to GitHub:

1. Create another fine-grained token with **only** read and write **Issues** on the repositories you want (nothing else).
2. Store it: `dotnet user-secrets set "GitHub:IssuesToken" "<token>" --project RepoHealthMonitor.Api` (`GitHub__IssuesToken` when deployed).

Then each open issue gets a **Create GitHub issue** button. It opens a box showing the exact title and description that will be posted, so nothing is sent blind. Leave them as they are, or change them and add your own notes; what is in the boxes is what is posted, and **Reset to the default text** brings the original back. (An issue on a public repository is visible to everyone, and the box says so.) The default text holds the title, what the check found, its code and severity, and the date it was first found, and never includes scores. GitHub's limits apply: 256 characters for the title, 65,536 for the description. Once created, the button becomes a link to the issue.

An app issue creates at most one GitHub issue: clicking twice, or from two tabs, returns the same one. The two are not kept in sync afterwards, so close the GitHub issue yourself once the problem is fixed. If GitHub refuses (the token lacks access, issues are switched off on that repository), you get a plain explanation and nothing is saved.

### Ignoring issues, and repositories you do not scan

**Ignore** (on the Issues page) hides an issue from every list and count, for a problem you have decided to live with. The issue is not deleted or closed: it stays open underneath, so a scan does not open a second one for the same problem. Find it under **Ignored** and click **Stop ignoring** to bring it back (the message that appears after ignoring also has an **Undo**). Friends never see ignored issues, and reports do not count an issue as open once it was ignored, but they do not rewrite earlier periods. An ignored issue can still fix itself: when its check passes, the next scan closes it like any other.

Ignoring **does not change the score**. To stop a check counting against one repository (for example a demo repository that will never have tests), switch that check off for the repository under **Rules**.

**A repository you do not scan has no issues to speak of.** Turn scanning off (Visibility page) and its issues leave the lists, the counts, the dashboard and the analytics. They are hidden, not closed, so they do not inflate "fixed" numbers, and they come back untouched if you turn scanning on again. Asking for that repository on the Issues page still lists them, marked *Not scanned*.

### Suggested fixes and draft pull requests

For a failing check the app can suggest the fix, built from plain templates (no AI). The **Suggested fix** button on an issue shows it, and the same text goes into the GitHub issue you create, so an issue says how to fix a problem and not only what is wrong.

| Problem | The suggestion |
| --- | --- |
| README missing, or sections missing | A README skeleton, or only the sections your rules require that are missing (added to the end; the rest is untouched) |
| `.gitignore` missing or bare | One for the project's language, or only the common patterns it lacks |
| No CI/CD | A GitHub Actions workflow that builds and tests, for .NET, Node, Python, Java (Maven/Gradle), Go, Rust and Flutter/Dart, chosen from the project's build files. **Shown to copy, never committed** (see below) |
| No description | The README's first sentence, to copy (a description is a setting on GitHub, not a file) |

There is no suggestion where guessing would be wrong: a license is a legal choice, tests depend on the project, and a stale repository needs work, not a file. If the project's language or layout means the commands cannot be known (no build file, PHP, Ruby, C++, a project in a subfolder), you get the reason instead. Every suggestion is worked out from the repository **as it is on GitHub now**, not from the last scan, and each one is tested against the real checker: applying it makes that check pass.

**Opening it as a pull request** is a third, separate switch. Create another fine-grained token with **Contents** and **Pull requests** read and write on the repositories you choose (and **not** Workflows, see layer 6), and store it: `dotnet user-secrets set "GitHub:FixesToken" "<token>" --project RepoHealthMonitor.Api` (`GitHub__FixesToken` when deployed). Then **Open draft pull request** appears in the suggestion, under the exact files and the pull request text, all editable. Nothing is sent until you click it. Right after you create a GitHub issue, the suggestion opens by itself.

It can only ever do one thing, and this is enforced in layers so no single mistake changes that:

1. **A new branch, never an existing one.** The commit goes on `repohealth/fix-<check>` (with `-2`, `-3` if the name is taken); creating a branch that exists is refused by GitHub, so nothing is overwritten. The default branch is never written to.
2. **A draft.** GitHub does not allow a draft pull request to be merged until you mark it ready for review, so it cannot be merged by accident, even by someone with the token.
3. **No merge code exists.** The app's GitHub writer has one method, "open a draft"; there is no way to merge, close or update anything. Tests run it against a recording fake GitHub and check that no request merges, updates or deletes, and that a failed attempt takes back only the branch it just made.
4. **Only suggested files, only added.** The files sent are checked against the suggestion: anything else is refused. New files must really be new, and additions go after the file's current content, in its own line-ending style, which is always kept exactly as it was.
5. **At most one per issue**, even with a double click, and if the repository changed since you looked, nothing is opened on stale information.
6. **Never anything under `.github/`.** A workflow runs code with the repository's secrets, so a change to one is the most dangerous file a tool could add. The app shows the CI workflow to copy and never commits it: the writer refuses any path under `.github/` (also `..`, `\` and case tricks) before it sends a single request, and the fix token should not have the **Workflows** permission, so GitHub would refuse it as well. The workflow it suggests is itself locked down: read-only `GITHUB_TOKEN`, a 15-minute limit, and no saved credentials.
7. **The token is the real boundary.** Everything above is the app behaving. What the token *can* do is decided on GitHub: three separate tokens (scan: read only; issues: Issues write only; fixes: Contents and Pull requests), each limited to the repositories you pick, so a leaked scan token cannot write anything at all.

If GitHub refuses (the token lacks access, the repository is empty), you get a plain explanation and nothing is opened. For extra safety you can also add a GitHub ruleset on your default branch that requires pull requests, so that even a direct push would be refused.

## Scanning

Scans run in the background, one at a time. Starting one returns `202` with a run id (or `409` if one is already running); poll the run for progress. The `Scanner` section of `appsettings.json` controls the schedule:

| Setting | Default | Meaning |
| --- | --- | --- |
| `Enabled` | `true` | Master switch for the scheduler (manual scans still work) |
| `WeeklyDay` / `WeeklyHourUtc` | `Monday` / `8` | Weekly scheduled scan |
| `CatchUpOnStartup` | `true` (off in Development) | Scan at startup if no scan completed in the last `StaleAfterDays` |
| `StaleAfterDays` | `7` | Age after which the data counts as stale |

At startup, scans left `Running` by a crash or restart are marked failed. The lock is per process; a second running instance would not know about it.

## Authentication

Three audiences: guests (no login), friends (redeem a passcode) and the admin (GitHub login). Both logged-in kinds get the same kind of session:

- A signed JWT in an **httpOnly, SameSite=Strict, Secure** cookie (`rh_session`). Scripts cannot read it, it is never put in a URL, and an `Authorization` header is ignored.
- Roles `friend` and `admin`, enforced by the policies `Friend` (friend or admin) and `Admin`. Admin sessions last `Auth:AdminSessionHours` (default 8). A friend session lasts as long as its passcode.
- **Signing out ends every admin session, not only this browser's.** Admin tokens carry a session version that is kept in the database; signing out raises it, so a copy of the cookie taken from anywhere stops working. The allow-list of admin ids is also checked on every request, not only at sign-in.
- Friend sessions are checked against the passcode table on **every request**, so revoking a passcode ends live sessions immediately.
- Every state-changing request under `/api` must carry an `X-Requested-With` header (CSRF protection). The web client must send it on POST, PUT, PATCH and DELETE.
- `GET /api/auth/me` tells the web app who it is (`guest`, `friend` or `admin`), since it cannot read the cookie. `POST /api/auth/logout` clears the session.
- Errors, including 401 and 403, are `application/problem+json`; unhandled exceptions never leak details.

### Admin sign-in (GitHub)

`GET /api/auth/github/login` sends the browser to GitHub; GitHub returns it to `GET /api/auth/github/callback`, which creates the admin session and redirects to `/admin` (or to `/admin/login?error=...`). It uses the OAuth authorization code flow with:

- a random `state` and a PKCE verifier, kept in a signed, single-use, 10-minute cookie (`rh_oauth`, SameSite=Lax because the browser returns from github.com; the session cookie stays Strict);
- **the numeric GitHub user id** (`Auth:GitHub:AllowedUserId`, not the username) deciding who is admin, so a re-registered username gets nothing;
- no scopes and no `redirect_uri`, and the GitHub access token is used once to read the user id and then discarded;
- only fixed on-site redirect targets, so no open redirect.

**Setting it up locally.** Create an OAuth App at github.com/settings/developers → OAuth Apps → New OAuth App, with Homepage URL `http://localhost:5173` and Authorization callback URL `http://localhost:5173/api/auth/github/callback`. Then store its credentials outside the repo:

```bash
dotnet user-secrets set "Auth:GitHub:ClientId" "<client id>" --project RepoHealthMonitor.Api
dotnet user-secrets set "Auth:GitHub:ClientSecret" "<client secret>" --project RepoHealthMonitor.Api
```

Deployed, use `Auth__GitHub__ClientId` / `Auth__GitHub__ClientSecret`, and a second OAuth App whose callback is the public site's `/api/auth/github/callback`. Without credentials the app still runs and logs a warning, and the sign-in page says sign-in is not set up.

### Friend passcodes

The admin creates a passcode with a label and a lifetime in hours (1 to 720). It looks like `K7QM-2XPD-9RTA-4WNC`: 16 characters (about 79 bits) from an alphabet without look-alikes, typed forgivingly (any case, dashes and spaces optional). Only its SHA-256 is stored, and the plaintext is shown **once**, when it is created.

| Endpoint | Who | What |
| --- | --- | --- |
| `POST /api/admin/passcodes` `{ label, hours }` | admin | Create; returns the code once |
| `GET /api/admin/passcodes` | admin | List with status (Active, Expired, Revoked), last use and redeem count. Never the code or hash |
| `DELETE /api/admin/passcodes/{id}` | admin | Revoke. Live sessions from it end immediately |
| `POST /api/friend/session` `{ code }` | anyone | Redeem for a friend session cookie |

Wrong, malformed, expired and revoked codes all produce the identical `401`, so nothing can be learned by probing. Redeeming is rate limited per client (`Passcodes:RedeemPermitLimit` / `RedeemWindowSeconds`, default 5 per 60 s; successful attempts count too), and answers `429` with `Retry-After`.

The limit is per client address, so the API must know how many proxies are in front of it: set `Proxy:ForwardLimit` to `1` behind Render alone (default) or `2` when Vercel rewrites `/api` to Render. Too low and everyone shares one address; too high and a client can spoof its own.

**Signing key.** Set `Auth__Jwt__Secret` (at least 32 characters) in production. The app refuses to start without it. In Development a random key is generated at startup, so no secret is committed; sessions reset when the API restarts. `Auth:Jwt:Issuer` / `Audience` and `Auth:CookieName` are optional.

## Security

What was tried against the app, what stops it, and what is left to you. The attacks below are permanent tests (`RepoHealthMonitor.Server/RepoHealthMonitor.Api.Tests/Security/`), and were also run by hand against a live API and PostgreSQL.

| Attack | What happens |
| --- | --- |
| Merge to `main`, push, delete a branch, close or edit a pull request | No code or route exists for any of it. Source-scan tests fail the build if a merge, update, delete, push or force call appears in the GitHub writer, and a recording fake GitHub confirms the only requests ever sent are "create a branch, add files, open a draft" |
| Trigger a workflow, or plant one | Nothing under `.github/` is ever written |
| Call an admin route as a guest or friend, with a forged, expired, unsigned (`alg: none`), wrong-key, wrong-audience or downgraded token | `401`/`403` on every route. A test walks **every route the app has** as each kind of visitor, so a new route added without protection fails the build. Anything unmatched requires a login too |
| Steal a session cookie | Cookie is httpOnly, Secure, SameSite=Strict, and never in a URL. Signing out kills every admin session; friend sessions die when the passcode is revoked |
| Make the browser do something for an attacker (CSRF) | Every unsafe request needs `X-Requested-With`, and cookies are SameSite=Strict |
| Read a hidden, friends-only or private repository as a guest | The answer for a hidden repository is byte-for-byte the same as for one that does not exist. Guessing every id finds nothing. Private repositories are never stored with any audience, and a check constraint in the database refuses the combination |
| Guess passcodes | 5 attempts a minute per address, and a site-wide total, so claiming a new address on every request (`X-Forwarded-For`) does not help. About 79 bits of randomness, stored only as a hash |
| Send huge, malformed, deeply nested or hostile input | Bodies are capped (16 KB for anyone not signed in), malformed input gives a plain `4xx` that names no internal type, and regexes that read repository text have time limits |
| Find secrets in a response, error or header | The five secrets are planted with recognisable values and every route is read as every kind of visitor: none appears |
| Leave a page open in a frame, sniff types, inject script | `X-Frame-Options`, `nosniff`, `Referrer-Policy` and a strict Content Security Policy on API responses and, via `vercel.json`, on the site. The web app loads only its own scripts, styles and fonts (self-hosted), and may only talk to its own origin. Links out are only accepted if they are on `github.com` |

**Left to you (deployment):**

- **GitHub tokens**: keep the three tokens separate and limited to the repositories you want. The fix token must not have **Workflows**.
- **A branch ruleset** on `main` that requires pull requests. It costs nothing, and it means that even a stolen token with write access cannot push directly.
- **Signing key and secrets** only in the host's secret store (`Auth__Jwt__Secret` of at least 32 characters, with a healthy mix of characters; weak ones are refused at start-up). Never in the repository.
- **`Proxy:ForwardLimit`** must match the proxies in front of the API (see Friend passcodes). Too high lets a caller choose their own address for the per-address limits; the site-wide totals (`RateLimits:*`) still hold either way.
- **`AllowedHosts`** is `*` in the repository; set it to your API's host name when deployed.
- **The development database** listens on `127.0.0.1` only (`docker-compose.yml`). Its password is a well-known development one, so never expose that container.
- **Privacy** between scans: every hour (`Scanner:SyncEveryMinutes`, `0` turns it off) the app asks GitHub which repositories are still public, so one you make private is taken off every audience within the hour, not at the next weekly scan.

## Friend API (friend or admin session)

| Endpoint | Returns |
| --- | --- |
| `GET /api/friend/repos` | `{ summary, repos }`: like the public list, plus open-issue counts per repo and in total |
| `GET /api/friend/repos/{id}` | `{ repo, checks, openIssues, recentlyClosed, history }`: the latest scan's checks with points and messages, open issues (most severe first), the 5 most recently fixed, and the last 12 scores |

Friends see repos that are public **or** friends-only, and tracked. Hidden, untracked and nonexistent repos give an identical `404`. Friends never receive visibility flags, GitHub ids, rules or passcode data, and responses are `no-store` (access can be revoked at any moment). Who may see what is decided in one place, `RepositoryVisibility`, shared by the guest and friend endpoints.

Web app: `/friends/login` takes the passcode; `/friends` lists the repos; `/friends/repos/{id}` shows the breakdown. If access ends while a page is open (expired or revoked), the next request sends the visitor back to the passcode page with an explanation.

## Public API (no login)

| Endpoint | Returns |
| --- | --- |
| `GET /api/public/repos` | `{ summary, repos }`: totals and average score, plus one card per visible repo (name, description, language, link, score, status, last scan), best first |
| `GET /api/public/repos/{id}` | `{ repo, history }`: the same card plus the last 12 scores, oldest first, for a trend chart |

A repo is visible to guests only when it is public **and** tracked. Hidden and nonexistent repos both return an identical `404`. Guests never receive check results, issues or rules. Responses are cacheable for 5 minutes.

## Admin API (admin session only)

Everything here needs the admin session (guests get `401`, friends `403`) and is never cached. State-changing calls also need the `X-Requested-With` header.

| Endpoint | Returns |
| --- | --- |
| `GET /api/admin/repos` | `{ summary, repos }`: **every** repo (hidden, untracked, forks) with its visibility flags, score, score change since the previous scan, and open issues. The summary counts each audience |
| `GET /api/admin/repos/{id}` | The repo plus its latest checks, open issues, the 20 most recently fixed, and the last 26 scores |
| `POST /api/admin/scans` | Starts a scan in the background: `202` with `{ runId }` and a `Location`, or `409` if one is already running |
| `GET /api/admin/scans?limit=` | Recent runs (default 30, max 100), newest first, with each run's average score and change versus the run before |
| `GET /api/admin/scans/{id}` | One run (also how to poll a scan you started) with per-repo results: score, change, issues opened and closed during the run |
| `GET /api/admin/issues` | Paged issues. Issues of repositories that are not scanned are left out unless that repository is asked for with `repoId`. Filters: `state` (`open` default = failing and not ignored, `ignored`, `closed` = fixed, `all`), `repoId`, `severity`, `check`, `page`, `pageSize` (max 100). The summary always covers everything. Each item says if a GitHub issue was created from it, and `canCreateOnGitHub` says if that is set up |
| `PUT /api/admin/issues/{id}/ignored` | `{ ignored: true \| false }` (required). Ignores an issue or brings it back. Ignoring twice keeps the first time; a fixed issue cannot be ignored (`409`). An ignored issue is refused for GitHub issues, suggested fixes and pull requests (`409`) until it is un-ignored |
| `GET /api/admin/issues/{id}/fix` | The suggested fix for an issue: the exact files (`Create` = a whole new file, `Append` = text to add to the end of an existing one), a suggested description, and the pull request text. Read-only, needs no write token. `409` if the issue is fixed, `502` if GitHub cannot be read |
| `POST /api/admin/issues/{id}/fix/pull-request` | Opens the fix as a **draft** pull request on a new `repohealth/` branch. Optional body `{ title?, body?, files?: [{ path, action, content }] }` with the text you saw or edited; only suggested paths are accepted, and `action` must match what you were shown. At most once per issue (asking again returns the same one). `400` if `GitHub:FixesToken` is not set or the files are invalid, `409` if there is nothing to open or the repository changed, `502` if GitHub refuses. Nothing is opened on a failure |
| `GET /api/admin/issues/{id}/github/draft` | The default `{ title, body }` an issue would be posted with, to show and edit. Sends nothing to GitHub. Same refusals as creating |
| `POST /api/admin/issues/{id}/github` | Creates the issue on GitHub, at most once (asking again returns the same one). Optional body `{ title?, body? }` posts the admin's edited text; anything left out is the default, an empty `body` is posted empty. `400` if `GitHub:IssuesToken` is not set or the text is invalid (blank title, over GitHub's limits), `409` if the problem is already fixed, `502` with a plain explanation if GitHub refuses. Nothing is saved on a failure |
| `GET /api/admin/analytics?days=` | Trend of average scores per scan, status distribution, issues opened and closed, and the most improved repo, over 7 to 365 days (default 56) |
| `GET /api/admin/checks` | The checks the scanner runs (key, name, default weight and severity). The web app reads it for filter lists, so a new checker shows up without a web change |
| `GET/POST/DELETE /api/admin/passcodes` | Friend passcodes, see above |
| `GET /api/admin/reports?period=&date=` | A weekly or monthly report. `period` is `week` (Monday to Sunday) or `month`, in UTC; `date` is any day inside it (default today, so the current, unfinished period). Returns the average score against the previous period, scans finished, issues opened, fixed and still open at the end, the biggest improvers and decliners, and a row for every tracked repo. Dates before 2020 or in a period that has not started are `400` |
| `GET /api/admin/reports/export.csv?period=&date=` | The per-repo rows of the same report as a spreadsheet file (`repohealth-week-2026-09-14.csv`) |
| `GET /api/admin/rules` | The default rules, the sections a README can require, and the repos that have rules of their own |
| `PUT /api/admin/rules` | Replaces the default rules. Invalid input (unknown check or section, bad severity, every check off) is a `400` naming the problem |
| `GET/PUT/DELETE /api/admin/rules/repos/{id}` | One repo's own rules. `PUT` replaces them entirely (a repo either follows the default rules or has its own, never a mix); `DELETE` returns it to the defaults |
| `PUT /api/admin/repos/{id}/visibility` | `{ audience?: Hidden \| Friends \| Public, isTracked? }` for one repo. Either field may be left out; an unknown audience is rejected, never guessed |
| `PUT /api/admin/repos/visibility` | The same change for many repos at once (`{ ids, audience?, isTracked? }`), all or nothing |

Report scores are the last scan before the period ended, compared with the last scan before it began; a repo with no earlier scan has no change. Only repos tracked today are included. In the CSV, text a spreadsheet would run as a formula (a leading `=`, `+`, `-` or `@`) gets a leading apostrophe.

Rule changes apply from the next scan; past results keep the scores they were given. Only settings that differ from a check's defaults are stored.

Nonsense queries (unknown `state`, `pageSize=500`, `days=3`) are `400` problem responses, never `500`.

To try the API from curl you need a session cookie, so sign in through the web app first; there is no development back door.
