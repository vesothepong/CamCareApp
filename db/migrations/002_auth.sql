-- CamCare migration 002: authentication (Phase 6).
-- Apply after camcare-schema.sql:  psql -v ON_ERROR_STOP=1 -f db/migrations/002_auth.sql <database>

-- One-time codes sent by SMS. Only a keyed hash of the code is stored.
CREATE TABLE otp_challenges (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  phone       varchar(20) NOT NULL,
  code_hash   varchar(128) NOT NULL,
  expires_at  timestamptz NOT NULL,
  attempts    smallint NOT NULL DEFAULT 0 CHECK (attempts >= 0),
  consumed_at timestamptz,
  created_at  timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT otp_expiry_after_creation CHECK (expires_at > created_at)
);
CREATE INDEX otp_challenges_phone_idx ON otp_challenges (phone, created_at DESC);

-- Sign-in details on the account.
ALTER TABLE users
  ADD COLUMN phone_verified_at      timestamptz,
  ADD COLUMN failed_login_count     smallint NOT NULL DEFAULT 0 CHECK (failed_login_count >= 0),
  ADD COLUMN locked_until           timestamptz,
  ADD COLUMN totp_secret_protected  varchar(512),
  ADD COLUMN totp_enabled_at        timestamptz,
  ADD COLUMN totp_last_step         bigint,
  ADD CONSTRAINT users_totp_enabled_needs_secret CHECK (totp_enabled_at IS NULL OR totp_secret_protected IS NOT NULL);

-- Which methods proved the identity of a session (for example "pwd mfa"), kept across refreshes.
ALTER TABLE refresh_tokens
  ADD COLUMN amr varchar(60) NOT NULL DEFAULT '',
  ADD CONSTRAINT refresh_replaced_needs_revoked CHECK (replaced_by IS NULL OR revoked_at IS NOT NULL);

-- A provider can only move along the verification path, and a verified provider always has a verification time.
CREATE FUNCTION provider_status_guard() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.status IS DISTINCT FROM OLD.status THEN
    IF NOT ((OLD.status::text, NEW.status::text) IN (
          ('draft', 'pending'), ('rejected', 'pending'), ('pending', 'verified'),
          ('pending', 'rejected'), ('verified', 'suspended'), ('suspended', 'verified'))) THEN
      RAISE EXCEPTION 'illegal provider status change % -> %', OLD.status, NEW.status USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF NEW.status = 'verified' AND NEW.verified_at IS NULL THEN
      NEW.verified_at := now();
    END IF;
  END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER provider_profiles_status_guard BEFORE UPDATE ON provider_profiles FOR EACH ROW EXECUTE FUNCTION provider_status_guard();

GRANT SELECT, INSERT, UPDATE, DELETE ON otp_challenges TO camcare_app;
