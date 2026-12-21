-- CamCare migration 009: alerts. The in-app inbox (the bell) and Telegram alerts through the CamCare bot.
-- New database: docker compose loads it. Existing database, keeping its data:
--   docker compose exec -T db psql -U postgres -d camcare -v ON_ERROR_STOP=1 < db/migrations/009_alerts.sql

BEGIN;

-- Each alert can point at the booking or chat it is about, so the app opens the right screen
-- and a reminder goes out only once per booking.
ALTER TABLE notifications
  ADD COLUMN booking_id      uuid REFERENCES bookings (id) ON DELETE SET NULL,
  ADD COLUMN conversation_id uuid REFERENCES conversations (id) ON DELETE SET NULL;

CREATE INDEX notifications_user_created_idx ON notifications (user_id, created_at DESC);
CREATE INDEX notifications_booking_kind_idx ON notifications (booking_id, kind) WHERE booking_id IS NOT NULL;
-- Alerts still to send to Telegram (sent_at is the time Telegram took it).
CREATE INDEX notifications_telegram_due_idx ON notifications (created_at) WHERE sent_at IS NULL;

-- One Telegram chat per person, and one person per chat. Only the chat id is kept: no Telegram name or phone number.
CREATE TABLE telegram_links (
  user_id   uuid PRIMARY KEY REFERENCES users (id) ON DELETE CASCADE,
  chat_id   bigint NOT NULL UNIQUE,
  linked_at timestamptz NOT NULL DEFAULT now()
);

-- One-time codes for the link t.me/<bot>?start=<code>. Only a hash is stored; a code works once, for 10 minutes.
CREATE TABLE telegram_link_codes (
  code_hash  char(64) PRIMARY KEY,
  user_id    uuid NOT NULL REFERENCES users (id) ON DELETE CASCADE,
  expires_at timestamptz NOT NULL,
  used_at    timestamptz,
  created_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX telegram_link_codes_user_idx ON telegram_link_codes (user_id);

GRANT SELECT, INSERT, UPDATE, DELETE ON telegram_links, telegram_link_codes TO camcare_app;

COMMIT;
