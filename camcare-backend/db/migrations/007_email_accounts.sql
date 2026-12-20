-- CamCare migration 007: customers and providers sign in with email and password; codes to reset a password go by email.
-- New database: docker compose loads it. Existing database, keeping its data:
--   docker compose exec -T db psql -U postgres -d camcare -v ON_ERROR_STOP=1 < db/migrations/007_email_accounts.sql

-- One account per email address. Emails are stored in lower case by the app; the index makes sure of it.
UPDATE users SET email = lower(trim(email)) WHERE email IS NOT NULL AND email <> lower(trim(email));
CREATE UNIQUE INDEX users_email_unique ON users (email) WHERE email IS NOT NULL;
ALTER TABLE users ADD CONSTRAINT users_email_lower CHECK (email IS NULL OR email = lower(email));

-- Codes to reset a forgotten password. Only a keyed hash of the code is stored.
CREATE TABLE password_resets (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  user_id     uuid NOT NULL REFERENCES users (id) ON DELETE CASCADE,
  code_hash   varchar(128) NOT NULL,
  expires_at  timestamptz NOT NULL,
  attempts    smallint NOT NULL DEFAULT 0 CHECK (attempts >= 0),
  consumed_at timestamptz,
  created_at  timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT password_reset_expiry_after_creation CHECK (expires_at > created_at)
);
CREATE INDEX password_resets_user_idx ON password_resets (user_id, created_at DESC);

GRANT SELECT, INSERT, UPDATE, DELETE ON password_resets TO camcare_app;
