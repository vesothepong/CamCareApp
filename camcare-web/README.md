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

## Chat (10.7)

- **One live connection** to `/hubs/chat` (SignalR) opens while the provider area is on screen (`src/lib/chat.ts`).
  It only listens: the hub pushes `message` and `read` events, and sending goes through the REST routes.
  It reconnects by itself and then reloads what it missed; a yellow line shows while it is offline.
- **Chat tab badge**: the number of unread messages, kept up to date from the live events.
- **Chat list and conversation**: `/provider/chat` and `/provider/chat/:id`; side by side from 1024 px,
  separate screens on phones. Messages show oldest first with day headers, "Load earlier messages",
  photos, quotation cards (linking to the booking), system notes and "Seen" under your last read message.
- **Sending**: Enter sends, Shift+Enter adds a line. A message shows as "Sending…" until the backend answers;
  a failed one stays with "Try again" and "Remove". Photos are shrunk to 1600 px JPEG under 5 MB before upload.
- **Photo links** last 15 minutes; when one stops loading, the chat fetches fresh links (at most once a minute).
- **Closed chats**: after a booking ends the chat can still be read, but the message box is replaced by a note.
- **From a booking**: "Message the customer" opens (or starts) that booking's chat.

## Earnings (10.8)

- `/provider/earnings?month=2026-12` reads `GET /api/v1/provider/earnings`.
- **Earned / On hold / Under review** cards over all time. Under review only shows when there is some.
- **Six-month chart**: each column is a button with the amount written on it; the chosen month is solid blue,
  bold and underlined (not colour alone). The arrows move a month back or forward (never into the future).
- **Month summary**: paid jobs, your earnings and CamCare's fee for the chosen month.
- **Paid jobs**: every job paid that month with total, fee, earnings and state; each opens its booking.
- Months follow Cambodia time, by the moment the customer paid.

## Admin: provider applications and categories (10.9)

- **Applications queue** (`/admin/applications`): waiting applications, oldest first, with how long each has waited
  (amber from 2 days, the target). The menu shows how many are waiting.
- **Review** (`/admin/applications/:id`):
  - Shows who applied (phone and email link straight to a call or mail), what they offer and what they wrote.
  - Document previews: photos inline, PDFs as a card. Each opens full size in a new tab. Links last 10 minutes, so the page fetches fresh ones every 8.
  - Documents from earlier submissions are folded away, and the history shows past decisions and reasons.
  - **Approve** asks for a confirmation. **Reject** needs a reason; three common reasons can be tapped in. The applicant sees the reason exactly as written.
  - After deciding, "Next application" opens the next one in the queue.
- **Categories** (`/admin/categories`):
  - Create and edit categories: English and Khmer names, how customers book (fixed price or quote after inspection), an optional CamCare fee in place of the standard one, the order, and the documents applicants must upload (the known ones, or a new type typed in).
  - Duplicate names show next to the name field.
  - Retiring asks first and can be undone with Restore. Retired categories are listed last, greyed out.

## Admin: overview, bookings, payments and users (10.10)

- **Overview** (`/admin`), refreshed every minute:
  - **What needs attention:** applications waiting, requests unanswered after 2 hours (red), problems reported (red), jobs waiting for the customer, unpaid bookings. Each card opens the matching list.
  - **Money paid:** today, last 7 days and last 30 days, plus CamCare's commission.
  - **The last 14 days** as columns.
  - **Bookings in motion** by status, each opening the filtered list.
  - **People:** customers, verified providers, new accounts this week.
- **Bookings, Payments and Users** are searchable, filtered and paged lists. The search, filters and page are kept in the address, so a filtered list can be reloaded or shared.
  - Search matches codes, names, businesses, emails and phone numbers. Local phone numbers like `012 345 678` work.
  - Lists are a table on wide screens and cards on phones.
- **Suspend and reinstate** (Users):
  - Asks first, and explains that a provider also disappears from search.
  - Not offered for admins, or for yourself.

## Settings and polish (10.11)

**Settings** (`/provider/settings`):
- **Your business:** the business name, type and kinds of jobs are shown but can't be changed, because CamCare checked them. The description customers read can be changed at any time (`PATCH /provider/profile`).
- **Your name:** shown to customers in chats.
- **Language:** used on the website and for the text messages CamCare sends.
  - It is saved on the account (`PATCH /me`), so a new browser follows it.
  - A choice made on a browser stays on that browser.
  - The English/ខ្មែរ switch saves to the account too.
- **Sign out on all devices:** asks first, then ends every session, this one included.

**Polish checks**, all passing:
- **Accessibility:** an axe-core scan (WCAG 2.2 AA rules) of every provider and admin page, in English on a computer and in Khmer on a phone.
  - Fixed: a low-contrast label, the booking details list structure, a link that had no name on phones, and chart buttons whose names now include their visible text.
- **Phones:** at 360 px wide nothing scrolls sideways, and controls are at least 44 px tall. The sign-in links and the remove button for working hours were made larger.
- **Khmer:**
  - Every English text has a Khmer one with the same `{{placeholders}}`; a test checks both files have the same keys.
  - The last English-only texts are translated: the unread count read aloud in Chat, and the "chat does not exist" message.
- The "coming in step…" placeholder page is gone: every page in the plan is built.
