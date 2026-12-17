# CamCare full test run (Phase 11.3)

The whole system on one Mac: the database and API in Docker, the provider/admin website, and the iPhone app in the
simulator. Tick each box. Anything that looks wrong, even a small thing, goes in **Notes** at the end with a screenshot.

## 0. Start everything

1. **Backend:** `cd ~/CamCareApp/camcare-backend && docker compose up --build`. Wait for `Now listening on: http://[::]:8080`.
2. **Website:** in a second window, `cd ~/CamCareApp/camcare-web && npm run dev`, then open http://localhost:5173.
3. **iPhone app:** open `camcare-ios` in Xcode and run on an iPhone simulator.
4. **Sign-in codes:** in a third window, `cd ~/CamCareApp/camcare-backend && docker compose logs -f api | grep "one-time code"`.

## 1. Automatic smoke test (2 minutes)

`cd ~/CamCareApp/camcare-backend && python3 tools/smoke-test.py`

It asks for the admin password and an authenticator code. If you have never signed in as admin on the website, do
section 4's first box first, so the authenticator is set up.

- [ ] Ends with `N/N passed`

## 2. Customer on iPhone (simulator)

- [ ] Sign in with a new phone number (e.g. 012 555 0101) and the code from the log window.
- [ ] Switch the app to ខ្មែរ and back: all texts change and nothing is cut off.
- [ ] Browse a category and open a provider. Their photo, rating, services and description show.
- [ ] Book a fixed-price service at a free time. The booking shows **New request**.
- [ ] Open the chat from the booking and send a message.

## 3. Provider on the website (second browser, or a private window)

Sign in at http://localhost:5173/sign-in. Use the provider from the smoke test (its phone is printed at the end), or apply as a new one.

- [ ] Overview shows the new request with Accept / Decline, and the Chat tab has a red badge.
- [ ] The customer's chat message is there. Reply to it: it appears on the iPhone **without** pulling to refresh.
- [ ] Send a photo from the website: the iPhone shows it.
- [ ] Accept the booking. On the iPhone it moves to **Waiting for payment**.

## 4. Admin on the website (another private window)

- [ ] Sign in at http://localhost:5173/admin/sign-in. The first time, set up the authenticator.
- [ ] Overview: "Bookings waiting for payment" counts the booking. Click it: the filtered list opens.
- [ ] Users: search the customer's phone as `012 555 0101`. It is found.

## 5. Pay, do the job, get paid

- [ ] iPhone: pay. The KHQR code shows with the amount and a countdown.
- [ ] Mark it paid with the simulator: `curl -X POST http://localhost:8080/api/v1/dev/payments/<payment id>/simulate-paid -H "Authorization: Bearer <token>"`, or let Claude give you the exact command.
- [ ] The iPhone shows **Paid**. The provider's Earnings shows the money **On hold**.
- [ ] Admin Payments lists it with the commission.
- [ ] When the booking time is near (from 1 hour before): provider **Start**, then **Done**. iPhone **Confirm** → provider Earnings moves it to **Earned**.

## 6. Quote-based job (AC repair)

- [ ] iPhone: request a quote-based service.
- [ ] Provider: accept, set an inspection time, then send a quotation with 2 lines.
- [ ] iPhone: the quotation card shows in the chat. Ask for a change.
- [ ] Provider: send version 2. iPhone: accept and pay.

## 7. Things that should be refused

- [ ] Provider: a time off that overlaps a paid booking, and hours that overlap. Clear messages, nothing saved.
- [ ] Admin: suspend the test provider. They are signed out within 15 minutes and hidden from the iPhone search. Reinstate them.
- [ ] Signed out: open http://localhost:5173/provider directly. You are sent to sign-in.

## Notes

| # | Where (app, page) | What happened | What you expected | Screenshot |
|---|---|---|---|---|
| 1 | | | | |
