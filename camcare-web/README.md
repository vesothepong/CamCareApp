# CamCare web (Phase 10)

The web platform for **providers** and **administrators**: React 19 + TypeScript, Vite, Tailwind CSS 4 with
shadcn/ui-style components, TanStack Query, React Router, i18next (English and Khmer), installable as an app (PWA).
Providers mostly work from their phones, so every page works from 375 px wide; from 1024 px a sidebar replaces the
bottom tabs.

## Run it

You need Node.js 20 or newer, and the backend running (`docker compose up` in `../camcare-backend`).

```bash
cd camcare-web
npm install        # first time, and after package.json changes
npm run dev        # http://localhost:5173
```

The dev server passes `/api` and `/hubs` to the backend at `http://localhost:8080`, so the browser only ever talks to
one address and the sign-in cookie (step 10.2) works the same as in production. To use another backend address:
`CAMCARE_API=http://192.168.1.20:8080 npm run dev`.

| Command | What it does |
|---|---|
| `npm run dev` | Development server with instant reload |
| `npm test` | Unit and component tests (Vitest) |
| `npm run typecheck` | TypeScript checks |
| `npm run lint` | ESLint |
| `npm run build` | Production build in `dist/` (checks types first) |

## Folders

| Folder | What it holds |
|---|---|
| `src/components/ui` | Buttons, cards, inputs, status pills, loading/empty/error states (the design system) |
| `src/components/layout` | The app frame: sidebar, phone top bar and bottom tabs, language switch |
| `src/pages` | One folder per area: `provider/`, `admin/` |
| `src/lib` | The API client, money and Cambodia-time formatting, helpers |
| `src/i18n` | `en.json` and `km.json`: every text in both languages (a test checks they match) |

## Plan

| Step | What |
|---|---|
| 10.1 | Foundation: tooling, design system, app frame, Khmer/English, installable app |
| 10.2 | Sign-in: providers by phone code, admins by password + authenticator; refresh token in a secure cookie |
| 10.3 | Becoming a provider: application form and its status |
| 10.4 | Provider bookings: requests to accept or decline, today's jobs, start and finish |
| 10.5 | Quotations: build, send and revise |
| 10.6 | Services, working hours, districts and time off |
| 10.7 | Chat with customers (live, with photos) |
| 10.8 | Earnings |
| 10.9 | Admin: provider applications and categories |
| 10.10 | Admin: overview, bookings, payments, users |
| 10.11 | Polish: Khmer review, accessibility and phone checks |
