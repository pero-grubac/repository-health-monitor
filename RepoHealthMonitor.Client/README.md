<div align="center">

# 🩺 RepoHealth Monitor Web

![Svelte](https://img.shields.io/badge/Svelte-5-FF3E00?logo=svelte&logoColor=white)
![SvelteKit](https://img.shields.io/badge/SvelteKit-Static_SPA-FF3E00?logo=svelte&logoColor=white)
![TypeScript](https://img.shields.io/badge/TypeScript-Typed_API-3178C6?logo=typescript&logoColor=white)
![Tailwind CSS](https://img.shields.io/badge/Tailwind_CSS-4-06B6D4?logo=tailwindcss&logoColor=white)
![TanStack Query](https://img.shields.io/badge/TanStack_Query-Data_Fetching-FF4154?logo=reactquery&logoColor=white)
![Vercel](https://img.shields.io/badge/Vercel-Hosting-000000?logo=vercel&logoColor=white)
![Tests](https://img.shields.io/badge/tests-207_passing-2EA44F?logo=vitest&logoColor=white)

<img src="../readme_assets/demo.gif" alt="RepoHealth Monitor demo: the public page, a friend signing in with a passcode, and the admin dashboard, issues with a suggested fix, analytics and visibility" width="900">

</div>

---

## 📌 Project Overview

**RepoHealthMonitor.Client** is the web app of [RepoHealth Monitor](../README.md): a single-page app built with Svelte 5 and SvelteKit that shows repository health scores to guests, gives friends the full breakdown behind a passcode, and gives the admin a dashboard to run scans, manage rules, visibility and passcodes, and turn issues into GitHub issues or draft pull requests.

It is a static build. All data comes from the [API](../RepoHealthMonitor.Server/README.md), always on the same origin.

---

## ✨ Features

### 🌍 Guests
- **Public page** with summary stats and a card per public repository: score ring, status, language, last scan
- **Repository page** with the score trend

### 🤝 Friends
- **Passcode sign-in** (`/friends/login`), forgiving about case, dashes and spaces
- **Check breakdown**, open issues, recently fixed issues and history for public and friends-only repositories
- Sent back to the passcode page with an explanation if access expires or is revoked mid-visit

### 🛡️ Admin
- **Dashboard** with stats and a scan button with live progress
- **Repositories** and **repository detail**: checks, issues, history chart
- **Issues**: filters, ignore and undo, **Create GitHub issue** with editable text, **Suggested fix** and **Open draft pull request**
- **Scan history**, **Analytics** (trend, status distribution, issues opened and closed) and **Reports** with CSV export
- **Rules** (global and per repository), **Visibility** (hidden, friends, public, in bulk) and **Passcodes**

### ⚙️ Everywhere
- Loading skeletons, empty and error states on every page
- Responsive layout, from phone width up
- Self-hosted fonts and a strict Content Security Policy: the page loads only its own scripts, styles and fonts, and talks only to its own origin

---

## 🛠️ Tech Stack

| Technology | Usage |
|------------|-------|
| Svelte 5 (runes) | UI components |
| SvelteKit + `adapter-static` | Routing, static SPA build with an `index.html` fallback |
| TypeScript | Typed API client mirroring the API's DTOs |
| TanStack Query for Svelte | Fetching, caching and refetching |
| Tailwind CSS 4 | Styling and design tokens |
| Lucide | Icons |
| Vitest | Unit tests for the page logic |
| Vercel | Hosting, `/api` rewrite to the API, security headers |

---

## 🚀 Setup & Run

### Prerequisites
- Node.js 22
- The API running on http://localhost:5000 (see [RepoHealthMonitor.Server](../RepoHealthMonitor.Server/README.md#-setup--run))

### 1. Install
```bash
cd RepoHealthMonitor.Client
npm install
```

### 2. Run
```bash
npm run dev
```

The app is on http://localhost:5173. The dev server forwards `/api` to `http://localhost:5000`, so nothing needs configuring and cookies work as they do in production.

### 3. Check and test
```bash
npm run check   # svelte-check and TypeScript
npm test        # Vitest
npm run build   # production build into build/, then scripts/check-link-preview.js checks the link preview tags and og-image.png
npm run preview # serve the build, with the same /api forwarding
```

---

## 📁 Project Structure

```
src/
├── routes/
│   ├── (public)/              guest pages: / and /repos/[id]
│   ├── friends/login/         passcode entry
│   ├── friends/(app)/         friend pages, behind a friend session
│   ├── admin/login/           GitHub sign-in
│   └── admin/(app)/           dashboard, repositories, issues, scans, analytics, reports, rules, visibility, passcodes
├── lib/
│   ├── api/                   typed API client, one file per audience
│   ├── components/            shared UI: ScoreRing, StatusBadge, ScoreChart, IssueList, FixPanel, RulesForm, ...
│   └── *.ts                   pure page logic (formatting, filters, rules form, reports), each with a *.test.ts
└── app.html, app.css
```

### Routes by audience

```mermaid
flowchart TD
    ME{{"GET /api/auth/me"}}
    ME -- guest --> P["(public)<br/>/ · /repos/[id]"]
    ME -- friend --> F["friends/(app)<br/>/friends · /friends/repos/[id]"]
    ME -- admin --> A["admin/(app)<br/>dashboard · repositories · issues · scans<br/>analytics · reports · rules · visibility · passcodes"]
    FL["/friends/login<br/>passcode"] -- "friend session" --> F
    AL["/admin/login<br/>Sign in with GitHub"] -- "admin session" --> A
```

An admin can open the friend pages too; a friend never sees the admin ones.

The guards in the `(app)` layouts only decide what to show. The API enforces every access rule on its own.

---

## 🔌 Talking to the API

```mermaid
sequenceDiagram
    participant UI as Svelte page
    participant Q as TanStack Query
    participant P as Vite proxy / Vercel rewrite
    participant API as RepoHealthMonitor.Api

    UI->>Q: createQuery(['admin','repos'])
    Q->>P: GET /api/admin/repos (rh_session cookie, same origin)
    P->>API: forwarded
    API-->>Q: 200 JSON, or 401/403 ProblemDetails
    Q-->>UI: data · loading · error state
    UI->>P: PUT /api/admin/repos/visibility + X-Requested-With
    API-->>UI: 200, then the related queries are refetched
```

- **Same origin, always.** Requests go to `/api/...` on the site itself: the Vite proxy forwards them locally, and Vercel rewrites them to Render in production. There is no CORS and no API address in the build.
- **Cookies, not tokens.** The session is an httpOnly cookie the app cannot read; `GET /api/auth/me` tells it who the visitor is.
- **CSRF header.** Every `POST`, `PUT`, `PATCH` and `DELETE` sends `X-Requested-With`, which the API requires.
- **Errors** arrive as ProblemDetails, and the client shows their message for client errors, never server internals.

---

## ☁️ Deployment (Vercel)

1. Import the repository in Vercel and set **Root Directory** to `RepoHealthMonitor.Client`.
2. Nothing else to set: [`vercel.json`](vercel.json) holds the build (`npm ci`, `npm run build`, output `build/`), the Node version comes from `package.json` (`22.x`), and there are no environment variables.
3. If the API's Render host name is not `repohealth-api.onrender.com`, change the `/api/:path*` rewrite in `vercel.json`.

`vercel.json` also:

- sends every other path to `index.html`, so reloading a page such as `/admin/issues` works;
- adds the security headers (`frame-ancestors 'none'`, `X-Frame-Options`, `nosniff`, `Referrer-Policy`, `Permissions-Policy`, HSTS, `Cross-Origin-Opener-Policy`);
- caches the hashed files under `/_app/immutable/` for a year, since their names change whenever their content does.
