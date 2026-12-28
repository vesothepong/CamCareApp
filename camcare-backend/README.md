# CamCare backend (Phases 5 to 8)

ASP.NET Core on .NET 10 (LTS), Clean Architecture, PostgreSQL 16.

## Layout

| Project | Role | Packages |
|---|---|---|
| `src/CamCare.Domain` | Business rules: Booking lifecycle and time limits, Quotation versions, Money, categories, services, working hours, availability, commission, User, OTP, refresh tokens, provider verification | none |
| `src/CamCare.Application` | Use cases, ports, TOTP (RFC 6238), session handling | none |
| `src/CamCare.Infrastructure` | EF Core mapping, repositories, JWT issuing, password and secret hashing, authenticator encryption | EF Core, Npgsql, IdentityModel |
| `src/CamCare.Api` | HTTP: endpoints, middleware, error handling, JWT validation, role policies, rate limits | OpenAPI, Swagger UI, JwtBearer |
| `tests/CamCare.SelfCheck` | 149 checks with no test framework (xunit arrives in Phase 11) | none |
| `tests/ApiHarness` | The real API compiled with in-memory stand-ins, plus `e2e.py` (45 HTTP checks). Test use only | none |
| `tools/CamCare.Tryout` | Plays admin, provider and customer against your running backend, end to end | none |
| `db/` | `camcare-schema.sql` (001), `migrations/002_auth.sql`, `migrations/003_marketplace.sql`, `migrations/004_customer_profiles.sql`, tests, DBML | n/a |

## Run it (first time, or after an update that changes the database)

```bash
cp .env.example .env
openssl rand -base64 48         # run twice; paste the results as JWT_SIGNING_KEY and OTP_HMAC_KEY in .env
# set POSTGRES_PASSWORD and SEED_ADMIN_PASSWORD in .env too (admin password: 12+ characters, without "admin")
docker compose down -v          # only if you ran an older version: the database loads migrations only when empty
docker compose up --build
```

Swagger UI: http://localhost:8080/swagger (Development only).

Then, in a second terminal, walk through the whole app (needs the .NET 10 SDK):

```bash
dotnet run --project tools/CamCare.Tryout
```

It signs in as the admin (and sets up the authenticator the first time), signs up a provider and a customer with one-time codes read from the API log, approves the provider, creates services and hours, books a cleaning, accepts it, and runs a quotation with a revision. Run it again any time; it reuses the same accounts.

## Accounts: email and password

Customers and providers sign up and sign in with **email and password** (8+ characters). The phone number is required
at sign-up and can be changed on the profile (`PATCH /me` with `phone`); it is not checked with a code.

| Route | What it does |
|---|---|
| `POST /auth/register` `{email, password, displayName, phone, language?}` | Creates a customer account and signs in (409 `auth.email_taken` / `auth.phone_taken`) |
| `POST /auth/login` `{email, password}` | Signs in (admins also send `totpCode`) |
| `POST /auth/password/forgot` `{email}` | Emails a 6-digit code (15 minutes, once a minute, 5 an hour). Same answer for unknown emails; admins are not reset by email |
| `POST /auth/password/reset` `{email, code, newPassword}` | Sets the new password, ends every other session, signs in. 5 wrong codes lock the code |

**Email:** without SMTP settings in `.env`, the email is written to the API log (`docker compose logs api | grep "email to"`;
the code is the last word of the subject). For real email, fill the `SMTP_*` values in `.env` (Gmail app password now, Brevo later).

**Existing database:** add migration 007 without losing data:
```bash
docker compose exec -T db psql -U postgres -d camcare -v ON_ERROR_STOP=1 < db/migrations/007_email_accounts.sql
```

Sign-in with a phone code (below) is now only for development tools and tests: outside Development the routes are not
mapped unless `Auth:PhoneCodes` is true.

## Try sign-in (Phase 6)

In Development the one-time code is written to the API log instead of an SMS. In a second terminal:

```bash
# 1. ask for a code, then read it from the log
curl -s -X POST localhost:8080/api/v1/auth/otp/request -H 'Content-Type: application/json' -d '{"phone":"012 345 678"}'
docker compose logs api | grep "one-time code" | tail -1

# 2. sign in with that code (replace 123456)
curl -s -X POST localhost:8080/api/v1/auth/otp/verify -H 'Content-Type: application/json' \
  -d '{"phone":"012 345 678","code":"123456","displayName":"Sokha"}'

# 3. use the accessToken from step 2
curl -s localhost:8080/api/v1/me -H "Authorization: Bearer <accessToken>"

# 4. get a new pair with the refreshToken (each refresh token works once)
curl -s -X POST localhost:8080/api/v1/auth/refresh -H 'Content-Type: application/json' -d '{"refreshToken":"<refreshToken>"}'
```

### First admin and the second factor

Set `SEED_ADMIN_EMAIL` and `SEED_ADMIN_PASSWORD` (12+ characters) in `.env`, restart, then remove the password from `.env`.

```bash
# sign in (no second factor yet), then start the authenticator setup
curl -s -X POST localhost:8080/api/v1/auth/login -H 'Content-Type: application/json' -d '{"email":"<email>","password":"<password>"}'
curl -s -X POST localhost:8080/api/v1/admin/mfa/enroll -H "Authorization: Bearer <accessToken>"
```

Type `secretBase32` into an authenticator app ("enter a setup key"), then confirm with the 6-digit code at `POST /api/v1/admin/mfa/confirm` (`{"code":"123456"}`). From then on `POST /auth/login` also needs `"totpCode"`, and admin data (`/api/v1/admin/provider-applications`) is open only to a session that used it.

## The marketplace (Phase 7)

All routes are under `/api/v1`. Enums travel in snake case (`fixed_price`, `payment_pending`, `monday`); times are ISO 8601 with an offset.

| Who | Route | What it does |
|---|---|---|
| Anyone | `GET /categories?lang=km` | Active categories, Khmer name when present |
| Anyone | `GET /providers?categoryId=&district=&minRating=&maxPrice=&sort=rating\|price\|response&page=&pageSize=` | Search: verified providers only, up to 50 a page |
| Anyone | `GET /providers/{id}` | Public profile: services in active categories, districts, rating, finished jobs (`completedJobs`) and the 3 newest reviews (`recentReviews`) |
| Anyone | `GET /providers/{id}/reviews?page=&pageSize=&lang=` | All visible reviews, newest first, up to 50 a page. The reviewer shows as a short name ("Srey P."), never a phone number |
| Anyone | `GET /services/{id}/availability?date=2026-12-17` | Free start times that day (Phnom Penh time, every 30 minutes, at least 2 hours ahead, up to 60 days) |
| Anyone | `GET /services/{id}/availability?date=2026-12-17&include=taken` | Every time in the provider's hours that day, each with `available: true/false`, so the app can grey out taken times (time off is left out) |
| Anyone | `GET /services/{id}/availability/days?from=2026-12-17&days=14` | Free and total times for each day (1 to 31 days), for the day picker: `free: 0` means full, `total: 0` means closed, and `tooLate: true` (only today) means the provider works but no job can still start 2 hours ahead and finish within their hours |
| Admin + second factor | `GET/POST /admin/categories`, `PUT /admin/categories/{id}`, `POST .../retire`, `.../restore` | Category list, create, edit, retire |
| Verified provider | `GET/POST /provider/services`, `PUT /provider/services/{id}`, `POST .../activate`, `.../deactivate` | Own services, only in approved categories |
| Verified provider | `GET /provider/schedule`, `PUT /provider/schedule/hours`, `PUT /provider/schedule/districts`, `POST/DELETE /provider/schedule/time-off` | Weekly hours (send times as `08:00:00`), districts, time off |
| Customer | `POST /bookings` | Request; a fixed-price service needs a free time from the availability route |
| Participants | `GET /bookings?as=provider&status=&page=`, `GET /bookings/{id}`, `GET /bookings/{id}/quotation` | Others get 404 |
| Provider | `POST /bookings/{id}/accept` (fixed price only), `/decline`, `/quotation`, `/start`, `/done` | Provider steps |
| Provider | `GET /bookings/{id}/quotation/check?start=&end=` | While writing a quotation: `commissionRate`, and `clashStart`/`clashEnd` when the provider already has a job at that time (a warning, not a refusal) |
| Customer | `POST /bookings/{id}/photos` | A photo of the problem with a price request (form field `photo`, JPEG or PNG, 5 MB, up to 3), while waiting for a price |
| Customer | `POST /bookings/{id}/quotation/{versionId}/decision` (`accept`, `request_revision`, `reject`), `/confirm` | Customer steps |
| Either | `POST /bookings/{id}/cancel` | Until payment; after payment only the customer, with a refund (see "Report a problem" for the provider) |
| Customer | `GET /bookings/{id}/review`, `POST /bookings/{id}/review` (`{"rating": 1-5, "reasons": [], "comment": "…"}`) | Review a completed job once. `canReview` says whether to show the rating card. 409 `review.not_finished` before completion, 409 `review.exists` the second time. 1 to 3 stars need at least one of `late`, `poor_work`, `rude`, `mess`, `price`, `other` (422 `review.reasons`), and `other` needs a few words (422 `review.other`); with 4 or 5 stars reasons are left out. Migration 025 |

**Instant booking.** A `fixed_price` service is booked by paying: `POST /bookings` answers with `payment_pending` and holds the time for 15 minutes, and the provider hears of it only once it is paid ("New paid job"). One unpaid booking at a time (409 `booking.pay_first`). Providers can switch it off with `PUT /provider/schedule/instant-booking` (`{"enabled": false}`); then every request waits for `/accept`, as described above. The public provider page says it per service (`instantBooking`). Migration 021.

**The address after payment.** For every kind of job the provider sees the address and the pin only once the customer paid.

**Price requests: the price first, the visit after payment.** A service without a fixed price (`quote_based`) goes: ask, price, pay, job. The customer describes the problem (`problemDescription` is required, 422 `booking.problem_required`) and can add photos. The request appears as a card in the chat (`request` on the message), where both can ask questions. The provider answers with `POST /bookings/{id}/quotation`, straight from `requested`: sending a price is the promise to do the job for it, so there is no separate accept (422 `booking.price_first`). A new price replaces the last one until the customer accepts. Accepting waits 15 minutes for the payment, and only a paid booking shows the provider the address and the pin; before that they get the district and `distanceKm`. A price is never valid past the start of the job it is for, and cannot be for a time that is already taken (409 `quotation.time_taken`). The provider has 6 hours of daytime to answer instead of 2, because they may ask something first. Visits before a price are gone (migration 020); `inspection_scheduled` stays only for old bookings.

**Ask up to 3 providers.** A price request can go to several providers at once: `GET /services/{id}/providers-to-ask?start=&lat=&lng=&district=` lists who else does the same kind of work, travels to the place and is free at that time, and `POST /bookings` takes their services in `alsoServiceIds` (at most two more; 422 `booking.too_many_providers`, `booking.ask_several`). Every provider gets their own booking and chat card, or none does (409 `booking.provider_busy` when one was booked meanwhile). The bookings share `requestGroupId`; a photo added to one goes to all. `GET /price-requests/{id}` shows the customer the answers side by side, cheapest first. A provider sees only how many were asked (`askedProviders`), never who or for what price. The customer accepts one price at a time (409 `booking.pay_first`), and when it is paid the others are cancelled with `choseAnother: true` and those providers are told (`ChosenProviders`). Such a request counts as one of the 5 waiting requests. Migration 022.

**Extra work.** The price the customer paid never goes up. When the provider finds a *different* problem during the job (`in_progress`, else 422 `extra.not_started`), they ask with `POST /bookings/{id}/extra-work` (`description`, `labor`, `parts`); the customer gets an alert and a card in the chat (`extra` on the message). They pay it with `POST /extra-work/{id}/payments/khqr`, or keep only the first job with `/extra-work/{id}/decline`; the provider can `/withdraw` it, but not while a code is open (409 `extra.paying`). One question at a time and three per job; the job cannot be marked done while one waits (409 `extra.waiting_answer`). An extra has its own payment (`payments.extra_work_id`) and its own ledger lines. Once paid it is added to the booking's total and commission (labour only), so earnings, payouts and refunds follow; a refund larger than one payment is split over the payments it came from. `GET /bookings/{id}/extra-work` lists them. Migration 023, database rules in `db/camcare-extra-work-tests.sql`.

**Report a problem.** Once a job is paid the provider cannot cancel it (422 `booking.report_instead`); before payment `/cancel` and `/decline` stay. They send `POST /bookings/{id}/problem` (form: `kind`, `text`, `photo`):

| `kind` | From when | Photo | What happens |
|---|---|---|---|
| `cant_do` | once paid | no | Cancelled at once, everything back to the customer, one mark on the provider's record |
| `cant_repair` | one hour before the job | yes | The customer is asked. Yes: everything back, no mark |
| `customer_absent` | the job's time | yes | The customer is asked. Yes: the provider keeps 20%, the customer gets the rest |

For the last two the booking becomes `disputed` and the money stays with CamCare. The customer answers with `POST /bookings/{id}/problem/answer` (form: `agrees`, and with `false` their `text` and an optional `photo`). After a no, or 24 hours without an answer, it appears in `GET /admin/money` and an admin says whose fault it was with `POST /admin/disputes/{id}/fault` (`provider`: everything back and a mark; `nobody`: everything back; `customer`: the provider keeps 20%). A customer's own report (`POST /bookings/{id}/report`) works as before; its decision can add a mark too (`"mark": true`). `GET /bookings/{id}/money` carries the provider's choices with their amounts (`problemOptions`), both sides with photo links (`dispute`), and `marked` for the provider.

**Money outside CamCare.** For 7 days after a job, `askOutsidePayment` tells the app to ask the customer; `POST /bookings/{id}/outside-payment` (`paid`, and with yes `amount` and `note`) keeps the answer, once. A yes joins the admin's reports (`pay_outside`). The provider is never told. Migration 024, database rules in `db/camcare-problem-tests.sql`.

**A provider's record.** With 3 marks in 30 days a provider is paused (`provider_profiles.paused_at`): search, profile, free times and "ask several" leave them out, and a new booking gets 422 `provider.paused`. Jobs they already have go on. The provider sees their marks in `GET /provider/record` and gets an alert. `GET /admin/provider-checks` lists paused providers first, then those with warning signs, and `POST /admin/provider-checks/{providerId}` (`{"note": "what you found"}`) shows them again; marks and signs then count from that moment. To stop a provider for good, suspend the account. Warning signs look at the last 30 days, prove nothing and change nothing by themselves:

| Sign | When |
|---|---|
| `many_cancelled` | At least 3, and at least half, of the agreed jobs ended without work |
| `mostly_parts` | At least 3 paid jobs, and parts are 60% or more of the money (parts carry no commission) |
| `low_price` | At least 3 jobs in a category at less than half of what others take there (90 days, 5 jobs of 2 providers) |
| `paid_outside` | 2 customers said they paid outside CamCare |
| `price_complaints` | 3 reviews with the reason "Price problem" |

**A receipt for parts.** When the customer paid for more than $20 (80,000 riel) of parts, `/done` answers 422 `receipt.needed` until the provider sent a photo with `POST /bookings/{id}/receipts` (form field `photo`, up to 3). The customer sees them in `GET /bookings/{id}/money` (`partsTotal`, `receiptUrls`), the admin in the provider checks. Migration 026.

How bookings hold time: a request does not block the calendar. Accepting a fixed-price job (or accepting a quotation) moves it to `payment_pending`, which holds the time for 15 minutes. The database exclusion constraint makes two holds on the same time impossible, even if two accepts arrive at once (the second gets 409 `booking.slot_taken`). Several customers may ask for the same time; accepting a second one while the first is paying gives 409 `booking.time_held`. When one of them pays, the other requests for that time, and prices sent for it, are declined and those customers are told (`TakenTimes`). One customer cannot repeat a request: an overlapping time with the same provider, or the same quotation service without a time, gives 409 `booking.already_requested`, and more than 5 waiting requests gives 409 `booking.too_many_waiting` (`RequestLimits`). On a waiting request, `othersWaiting` (provider only) and `timeHeld` say where it stands. A cancelled booking says who cancelled in `cancelledByProvider` (migration 018). A background job runs every minute: unanswered requests expire after 2 hours, unpaid holds after 15 minutes, and finished jobs confirm themselves after 48 hours. Set `Jobs__BookingTimeouts=false` on extra servers if only one should run it.

Commission is fixed on the booking when the price is agreed: the newest provider rule, else the category rule or override, else the global rule, else 12%.

Run the HTTP checks yourself (no database needed):

```bash
cd tests/ApiHarness && dotnet build -o /tmp/harness
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5099 Api__RequestsPerMinute=10000 dotnet /tmp/harness/ApiHarness.dll &
python3 e2e.py
```

## Becoming a provider (Phase 10.3)

The web platform's application form uses three routes besides `POST /provider/application`:

| Route | What it does |
|---|---|
| `GET /provider/required-documents?categoryIds=…` | The document types the chosen categories need (from `category_document_rules`) |
| `POST /provider/documents` | One document as multipart/form-data: `file` (JPEG or PNG photo up to 5 MB, or PDF up to 8 MB) and `docType`. Photos are cleaned like chat photos (no hidden location). Stored privately under `provider-docs/{user}/…`; answers `{ fileKey, docType, contentType, size }` |
| `GET /provider/application` | The person's own application: status, what was sent, each document's review status, and the admin's reason after a rejection. 404 `provider.no_application` before applying |

An application may only list files under its own applicant's folder (`provider.document_unknown` otherwise), so nobody can attach another person's ID. `tests/ApiHarness/e2e_provider_application.py` checks the whole path over HTTP (28 checks), including reject, fix and send again.

**A price for another time.** While a price waits for the customer and its job time is not the one they expect, the price (`previousStart`, `samePrice` on the chat card and on `GET /bookings/{id}/quotation`) also names the time they know: the last price's, or else the one they asked for. The apps then show the new time large, and the alert names it ("New time: Wed 30 Dec, 8:30 AM"). To change only the time, send the same lines again with another `proposedStart`. Nothing is agreed until the customer accepts and pays.

**Quotation status on booking lists (Phase 10.5).** Booking list and detail answers also carry `quotationStatus` for quote-based bookings (`pending`, `revision_requested`, `accepted`, …). When a customer asks for a new price the booking stays `quoted`, so this field is how the provider's list knows the next step is theirs.

**Changing a waiting application.** `PUT /api/v1/provider/application` takes the same body as sending one, but `documents` lists only new files: the others stay, and a replaced file is deleted. It works only while the application is `pending` (409 `provider.already_decided` afterwards) and keeps its place in the queue. The review answer carries `version` and `changedAt`; the decision sends `version` back, and 409 `provider.changed` means the applicant changed it in the meantime.

**Decided applications.** `GET /api/v1/admin/provider-applications/decided?status=approved|rejected&q=&page=&pageSize=` lists the history, latest decision first, with who decided and the reason. Suspended providers stay under `approved`.

**Reviewing an application (Phase 10.9).** `GET /api/v1/admin/provider-applications/{providerId}` (admin with a second factor) answers everything needed to decide:
- the applicant's name, phone and email;
- the business details and chosen categories;
- every document, with a private link valid for 10 minutes. `current: true` marks the ones sent with the latest submission; older ones stay as history;
- each submission with the admin's decision and note.

Identity documents are private, so every opening is written to the audit log as `provider.application_viewed`.

**Provider settings (Phase 10.11).** `PATCH /api/v1/provider/profile` `{ "bio": "…" }` changes the description on the provider's public profile:
- It is trimmed; empty clears it; the limit is 2000 characters (422 `provider.bio`).
- It needs no new review.
- The business name, type and documents can't be changed here, because an admin checked them.

`PATCH /api/v1/me` `{ "displayName", "language" }` (already there) keeps the person's name and preferred language.

## Security review (Phase 11.2)

### Checked and sound
- **Routes:**
  - Every route needs a signed-in user unless it is marked public (the default policy). Public routes are the catalog, provider profiles, availability, sign-in, health and signed file links.
  - Admin routes need an admin who passed the second factor.
- **Data of other people:**
  - Bookings, chats, payments, services, time off and provider documents are checked against the signed-in person.
  - Asking for someone else's id answers 404, so ids can't be probed.
- **Sign-in:**
  - JWTs are checked for issuer, audience, lifetime (30 s skew), signature and algorithm (HS256 only). The signing key must be strong or the API won't start.
  - Refresh tokens rotate, and a reused one is detected.
  - One-time codes are stored as HMACs, attempts are counted, and requests per phone are limited.
  - Admin passwords use PBKDF2-SHA512, with a dummy hash so timing doesn't reveal which emails exist, and a lockout after failed attempts.
  - The web refresh cookie is HttpOnly, SameSite=Strict, limited to the `/api/v1/auth` path, and needs the `X-CamCare-Client` header.
- **Files:**
  - Links are HMAC-signed with an expiry.
  - Only names the API itself makes are accepted (a strict pattern, so no paths outside the folder).
  - Photos are re-encoded (hidden data removed); PDFs are capped at 8 MB.
- **Payments:**
  - Only Bakong's answer marks a payment paid, and the amount, currency and receiving account must match.
  - The payment simulator exists only in Development.
- **Web:**
  - No raw HTML is inserted anywhere.
  - The access token lives in memory only.
  - The offline cache (service worker) never stores `/api` or `/hubs` answers.

### Changed in this step
| Change | Why |
|---|---|
| `Api:TrustedProxies` (addresses or networks) | Behind the reverse proxy every request seems to come from the proxy, so all users would share one rate limit (10 sign-ins a minute for everyone). Only the listed proxies' `X-Forwarded-For` is believed, and only its last entry (`ForwardLimit = 1`), so a client can't invent its own address. |
| Request bodies capped at 10 MB (`Api:MaxRequestBodyBytes`) | The server default was 30 MB; uploads need at most 8 MB. |
| Chat connections end when their token expires | A suspended or signed-out person could keep a live chat connection open. The apps reconnect at once with a fresh token. |
| Database port bound to `127.0.0.1` in `docker-compose.yml` | Other devices on the same Wi-Fi could reach PostgreSQL. |
| `Microsoft.Bcl.Cryptography` 10.0.16, Infrastructure builds with warnings as errors, `tools/check-build.sh` | Phase 11.1. |

HTTP checks: `tests/ApiHarness/e2e_security.py` (14 checks, on a fresh harness, about a minute).

### For Phase 12 (deployment)
- Set `ASPNETCORE_ENVIRONMENT=Production` and `Api__TrustedProxies__0` (the proxy's address).
- Use HTTPS only, and send these headers from the proxy for the web app: `Content-Security-Policy`, `Strict-Transport-Security` and `Permissions-Policy`.
- Production secrets live only in the server's environment, never in git. Generate new ones for production:
  - `JWT_SIGNING_KEY`
  - `OTP_HMAC_KEY`
  - the database password
  - the Bakong token
- **Rotate the Cloudflare R2 secret key** that was once pasted in a chat.
- Remove `Seed:AdminPassword` after the first admin exists.
- Set up database backups, and back up the data-protection keys volume (`/keys`), which protects the admins' authenticator secrets.

## Admin console (Phase 10.10)

Every route below needs an admin signed in with a second factor.

| Route | What it answers |
|---|---|
| `GET /api/v1/admin/overview` | What needs attention (applications waiting, requests unanswered after 2 hours, disputes, jobs waiting for the customer's confirmation, unpaid bookings), bookings by status, money paid today / 7 days / 30 days with CamCare's commission, the last 14 days (Cambodia time) and user counts |
| `GET /api/v1/admin/bookings?q=&status=&page=&pageSize=` | All bookings, newest first, with service, customer and provider names |
| `GET /api/v1/admin/payments?q=&status=&page=&pageSize=` | All payments, newest first, with booking code, method, amount, commission and gateway reference |
| `GET /api/v1/admin/users?q=&role=&status=&page=&pageSize=` | All accounts, newest first, with roles and, for providers, business name and status |
| `POST /api/v1/admin/users/{id}/status` `{ "suspend": true }` | Suspends or reinstates an account |

- **Search (`q`)**, ignoring case, matches:
  - a booking code;
  - a person's name or a business name;
  - an email;
  - a phone number, in local form too (`012 345 678` finds `+85512345678`);
  - a payment's gateway reference.
- **Filters** use the API's own words (`payment_pending`, `succeeded`, `provider`). An unknown one is refused with 422 `admin.filter`.
- **Pages** hold at most 50 rows.

**Suspending an account:**
- They can no longer sign in, and every session they have ends at once. An access token already issued lasts at most its 15 minutes.
- A verified provider also disappears from search and their public profile.
- Reinstating undoes both.
- Admin accounts can't be suspended here, and admins can't suspend themselves.
- Both actions are written to the audit log.

HTTP checks: `tests/ApiHarness/e2e_admin_console.py` (28 checks, on a fresh harness).

**Reviews:** the `reviews` table has been in the schema since Phase 4. Its triggers refuse a review of a booking that is not completed or not the customer's, and refresh the provider's `rating_avg` and `rating_count` after every change, so the API only inserts and reads. HTTP checks: `tests/ApiHarness/e2e_reviews.py` (20 checks, on a fresh harness).

## Payments with KHQR (Phase 8)

A booking that waits for payment can be paid with any Cambodian banking app through Bakong KHQR.

1. The customer asks for a code: `POST /api/v1/bookings/{id}/payments/khqr`. The answer holds `qr` (the text to draw as a QR image), the amount, the booking code and `expiresAt`. Asking twice gives the same code.
2. The customer pays in their banking app.
3. The app asks `GET /api/v1/payments/{paymentId}` every few seconds. Each call checks with Bakong; when the transfer is found, the payment becomes `succeeded` and the booking `paid`.

Rules: a code is for the exact booking total and lasts 10 minutes. Codes stop 2 minutes before the booking's 15-minute payment hold ends, so a late transfer cannot reach an expired booking. A transfer of a different amount never pays the booking. The database allows one succeeded payment per booking, and a payment's amount and code can never change (migration 005).

**Development:** nothing real is paid. After step 1, pretend the transfer arrived with `POST /api/v1/dev/payments/{paymentId}/simulate-paid` (Development only; the try-out does this in step 11). Set `BAKONG_ACCOUNT_ID` in `.env` to print your own account into the codes; otherwise a placeholder is used.

**Test payments while a Bakong token is saved:** the simulator only runs without a token. `BAKONG_TOKEN= docker compose up -d api` starts the API without it and leaves `.env` alone; "Simulate payment" in the app then works. Do not scan the code with a bank app in this mode: if your own account is in `.env` the transfer is real, and the booking would not be confirmed. `docker compose up -d api` goes back to real Bakong checks. Why Bakong failed is in the log: `docker compose logs api | grep "KHQR payments paused"`.

**Confirming payments (Phase 8.3):** each `GET /payments/{id}` and a background job (every 10 seconds) check every pending payment, so a booking becomes paid even if the customer closed the app. Bakong's public API allows 100 requests a day, so `PacedKhqrGateway` decides when Bakong is really asked: every 20 seconds in the first 2 minutes, then every 40 and every 75 seconds, and once more when the code ends. That is about 16 requests for a code nobody pays. When fewer than 20 requests are left today, no new codes are given (`BAKONG_DAILY_LIMIT` in `.env`). When Bakong does not answer, the payment simply stays pending and is asked again later. A transfer that arrives with another amount, another currency or to another account never pays the booking: the payment fails, the audit log records `payment.rejected_needs_refund`, and the customer can make a new code. A transfer seen after the booking already ended is kept and logged as `payment.after_booking_ended_needs_refund`. Refunds themselves come later.

**Money record:** each paid booking writes three ledger lines that balance: the total received (gateway, debit) = provider earnings (credit) + platform commission (credit). Bakong's answer is kept in `payment_events`.

**Provider earnings (Phase 10.8):** `GET /api/v1/provider/earnings?month=2026-12&lang=en` (provider only) reads the provider's earnings lines from this ledger. It answers:
- `balances` per currency, over all time:
  - `earned`: finished jobs.
  - `onHold`: paid, but the job is not finished and confirmed yet.
  - `underReview`: disputed, or cancelled after payment.
- `months`: the six months up to the chosen one, zeros included.
- `items`: every paid job of that month, with total, commission, earnings and state.

Months follow Cambodia time, by the moment the customer paid. Leaving out `month` means this month; a future or badly written month is refused with 422 `earnings.month`. Paying providers out (bank details, payout requests) is not built yet.

**Going live with Bakong:**
1. Register at https://api-bakong.nbc.gov.kh/register and verify your email. Bakong emails the token within 24 hours. Save it with `bash tools/bakong-token.sh` (what you paste stays hidden, and the token is tested first). A real token is long, starts with `eyJ` and has two dots; the short code from the first email is not the token. Tokens expire: get a new one at https://api-bakong.nbc.gov.kh/renew in time and save it the same way.
2. In `.env` set `BAKONG_ACCOUNT_ID` (the account that receives the money, for example yourname@aclb). While Bakong does not accept the token, or does not answer, customers get no KHQR code (503 `payment.unavailable`), so nobody pays without the booking being confirmed.
3. Restart. With a token, the real Bakong check replaces the simulator (also in Development), and the "simulate paid" route stops working. Bakong may refuse calls from servers outside Cambodia, so host the API in Cambodia or check this with your bank.
4. Before opening to customers, make one small real payment (for example a test service priced at $0.10) and check it ends as paid.

## Chat (Phase 8.4)

Customers and providers talk in the app. Only the two people in a chat can see it; anyone else gets 404, and the database refuses messages from anyone else too.

- `POST /api/v1/bookings/{id}/conversation`: the chat of a booking (created the first time either side opens it). `canWrite` is false once the booking was cancelled, declined, rejected or expired: the chat stays readable.
- `POST /api/v1/providers/{id}/conversation`: a customer's enquiry to a verified provider before booking (one per pair).
- `GET /api/v1/conversations`: the chat list, newest activity first, with the other person's name (the business name for providers), the last message and the unread count.
- `GET /api/v1/conversations/{id}/messages?limit=30&before=...`: messages, newest first. For older ones pass the `sentAt` of the oldest message you have.
- `POST /api/v1/conversations/{id}/messages` with `{ "body": "..." }`: 1 to 2000 characters.
- `POST /api/v1/conversations/{id}/read`: marks the other side's messages read.

**Live delivery:** apps connect to the SignalR hub at `/hubs/chat`, passing the access token as `?access_token=...` (WebSockets cannot send headers; the token is accepted in the URL only on this path). The hub sends `message` (a new message, to both people) and `read` (read receipts, to the sender). Messages are always sent through the REST route, so they are checked and saved before anyone sees them. An app that was closed catches up from the chat list.

### Photos in the chat (Phase 8.5)

`POST /api/v1/conversations/{id}/photos` as `multipart/form-data` with a `photo` field (JPEG or PNG, at most 5 MB; the app should resize first) and an optional `caption` (up to 500 characters). The server:

1. checks the file really is a JPEG or PNG by its bytes (a renamed file is refused);
2. removes the metadata phones add (GPS location, camera details, dates, comments), keeping only the JPEG orientation so photos are not shown sideways;
3. stores it privately under a random name and posts a `photo` message.

Messages carry a `photoUrl`: a private link that expires after 15 minutes. Listing the messages again gives fresh links. Nothing is public.

**Where photos are stored:** in a private Cloudflare R2 bucket when the R2 settings are in `.env`. Without them (development), in a local Docker volume capped at 200 MB; `docker compose down -v` empties it. Any other environment refuses to start without R2.

**Setting up Cloudflare R2** (free up to 10 GB a month; Cloudflare asks for a card when you turn R2 on). The dashboard may word these slightly differently:
1. In the Cloudflare dashboard, open **R2** and turn it on (free plan).
2. **Create a bucket** named `camcare-photos`. Location: Automatic, with the hint **Asia-Pacific**. Leave public access **off**.
3. Open **Manage API tokens**, then **Create API token**: permission **Object Read & Write**, applied to the `camcare-photos` bucket only. Copy the **Access Key ID** and **Secret Access Key** (the secret is shown once) and the **S3 endpoint**, which looks like `https://<account-id>.r2.cloudflarestorage.com`.
4. Put them in `.env`:
   ```
   R2_ENDPOINT=https://<account-id>.r2.cloudflarestorage.com
   R2_BUCKET=camcare-photos
   R2_ACCESS_KEY_ID=...
   R2_SECRET_ACCESS_KEY=...
   ```
5. Restart with `docker compose up --build`. In the try-out, step 12 now says "Stored in Cloudflare R2".

Keep these keys secret like every value in `.env`. If a key leaks, delete that token in Cloudflare and make a new one.

### Request and price cards in the chat (Phase 8.6)

When a provider sends or revises a quotation, a `quotation` message appears in the booking chat (the chat is created if needed), saved together with the quotation itself. When the customer accepts, asks for a new price or declines, a `system` note appears in their name. Both carry a `quotation` object with the version's number, total, currency, status, validity, lines, job time and the booking's status **as it is now**, so an old card shows "superseded" or "accepted" without being rewritten. Both are pushed live like any message. The database checks that a card points to a quotation of the chat's own booking and that only the provider posts cards (migration 006).

If the photo store refuses an upload (for example after an R2 key was deleted), the API answers **503 `storage.unavailable`** and logs the reason; the message is not saved.

## What has been verified, and what has not

The build environment had no access to NuGet.

- **Compiled and tested:** Domain, Application, the security helpers and SelfCheck: 257 checks pass (Phase 8 adds chat, quotation cards, photo cleaning, R2 request signing checked against Amazon's published examples, KHQR codes, the payment flow, the Bakong client against fake Bakong answers, the background checker and the ledger; Phase 7 adds category admin, services, schedules, availability, the whole booking lifecycle with both price paths, quotation versions, commission and time limits).
- **Run over real HTTP**, with in-memory stand-ins for the database and JWT: the API layer. Phases 7 and 8 have 76 end-to-end checks, including a message delivered live over SignalR and a photo upload served through a signed link (`tests/ApiHarness/e2e.py`), Phase 6 had 45 for sign-in.
- **The database** (schema plus migrations 002 to 006) passes 72 rule tests, 17 search tests, 5 customer-profile tests, 16 payment tests and 9 quotation-card tests on PostgreSQL 16. The two hand-written SQL queries in `Repositories.cs` (commission and search) were run against it too.
- **Written but not compiled here:** `CamCare.Infrastructure` (EF Core mappings and repositories, the JWT issuer, authenticator encryption, the admin seeder, the timeout job), `JwtAuthExtensions.cs` and `OpenApiExtensions.cs`. Build on your Mac first: if anything fails, it will be here. Their warnings-as-errors setting is off.
- **Fixed during the setup review (15 Dec):** `.env.example`, `.editorconfig` and `.gitignore` were missing (the Docker build stopped at `COPY .editorconfig`); added `.dockerignore`. New customers had no `customer_profiles` row, so their first booking failed (migration 004 creates it, with tests). Times in Phnom Penh time (+07:00) reached the database driver, which accepts only UTC: free times and quotations would have failed (now converted, and the test stand-ins refuse non-UTC times like the driver does). Enums are now also registered with the EF Core provider (needed by Npgsql 9 and later).
- **Fixed after the first real sign-up (15 Dec):** signing up with a phone number failed with "A related record does not exist." `audit_logs.actor_id` references `users(id)`, but nothing told EF Core about that link, so when a brand-new user and their own "you signed up" audit row were saved together, EF sometimes wrote the audit row first and Postgres rejected it — the user row it pointed at did not exist yet. `AuditRowConfiguration` and `RefreshTokenConfiguration` (the first session token has the same link) now declare it, so EF always saves the user first. No database reset needed for this one, just rebuild the API image.
- **Fixed on the first real booking (15 Dec):** accepting a fixed-price booking failed with "The change breaks a data rule." The code moved the booking from requested to accepted to payment_pending in one go, but EF sends only the end result, and the database allows no jump from requested straight to payment_pending (it records every step). The accept now saves "accepted" first, then the price step, inside one transaction (`IUnitOfWork.CheckpointAsync`). The test stand-in now enforces the same step rule, and reverting the fix makes the self-checks fail.
- **Fixed in Phase 7:** two Phase 6 mapping bugs that would have stopped the first run. `provider_profiles` was mapped twice (EF refuses that at start-up), and new child rows added to a loaded object (a provider document, a quotation version) would have been sent as UPDATE instead of INSERT, because every id is made in code. `AppDbContext` now tells EF that.
- **Package versions** `10.0.*`, `8.*` and `*` are placeholders: pin exact versions after the first restore.

## Security notes and decisions still open

- **No SMS provider yet.** Outside Development the API refuses to start until an `IOtpSender` for your SMS provider is registered. That is deliberate: it cannot silently run without sending codes.
- **Secrets.** `appsettings.Development.json` holds throw-away development keys. Production keys come from the environment and must differ. Anyone with the JWT key can forge sessions; anyone with the OTP key can work out stolen code hashes.
- **Authenticator encryption keys** live in the `/keys` volume, outside the database, but ASP.NET stores them unencrypted on disk. Protect that volume and back it up, or the admins lose their authenticators. Phase 12 moves them to a managed secret store.
- **Refresh tokens for the web platform (decided in Phase 10.2).** When a request carries `X-CamCare-Client: web`, sign-in, refresh and logout keep the refresh token in an HttpOnly, SameSite=Strict cookie limited to `/api/v1/auth` (Secure outside development) and leave it out of the JSON body; the iOS app is unchanged. The cookie is only read when that header is present, so other sites cannot use it. See `WebSession.cs`; `tests/ApiHarness/e2e_web_session.py` checks it over HTTP (11 checks).
- **No recovery codes** for admins who lose their authenticator yet. Today a database administrator must reset it.
- **Passwords** are hashed with PBKDF2-HMAC-SHA512, 210,000 rounds, upgraded at sign-in when the setting rises.
- TLS ends at the reverse proxy (Phase 12). Configure `ForwardedHeadersOptions.KnownProxies` for your host.
