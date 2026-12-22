-- Step 3: deleting an account (anonymised, records kept) and who changed the commission rate.
-- Run once on a database that has 010: psql -v ON_ERROR_STOP=1 -f 011_accounts.sql
BEGIN;

-- ---------- Deleted accounts ----------
-- A deleted account keeps its row (bookings, payments and reviews point to it) but nothing that identifies the person:
-- no phone, no email, no password, no authenticator, and the name "Deleted user".
ALTER TABLE users DROP CONSTRAINT users_phone_or_email;
ALTER TABLE users ADD CONSTRAINT users_phone_or_email CHECK (phone IS NOT NULL OR email IS NOT NULL OR status = 'deleted');
ALTER TABLE users ADD CONSTRAINT users_deleted_is_empty CHECK (
  status <> 'deleted' OR (deleted_at IS NOT NULL AND phone IS NULL AND email IS NULL AND password_hash IS NULL
                          AND totp_secret_protected IS NULL AND display_name = 'Deleted user'));
ALTER TABLE users ADD CONSTRAINT users_deleted_stays_deleted CHECK (status = 'deleted' OR deleted_at IS NULL);

-- A deleted account cannot come back: its row is anonymised, so "un-deleting" would bring back an empty person.
CREATE FUNCTION users_deleted_guard() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF OLD.status = 'deleted' AND NEW.status <> 'deleted' THEN
    RAISE EXCEPTION 'a deleted account cannot be restored' USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER users_deleted_guard BEFORE UPDATE ON users FOR EACH ROW EXECUTE FUNCTION users_deleted_guard();

-- A provider whose account was deleted leaves search from any state (draft, pending, rejected, verified): it becomes
-- suspended and stays so. Otherwise the verification path is unchanged.
CREATE OR REPLACE FUNCTION provider_status_guard() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.status IS DISTINCT FROM OLD.status THEN
    IF EXISTS (SELECT 1 FROM users WHERE id = NEW.user_id AND status = 'deleted') THEN
      IF NEW.status <> 'suspended' THEN
        RAISE EXCEPTION 'the provider''s account was deleted' USING ERRCODE = 'integrity_constraint_violation';
      END IF;
      RETURN NEW;
    END IF;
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

-- ---------- Commission changes ----------
-- The global rate is changed by adding a rule from now on; old rules stay as history. Bookings keep the rate they were priced with.
ALTER TABLE commission_rules
  ADD COLUMN changed_by uuid REFERENCES users (id),
  ADD COLUMN note       varchar(300);

COMMIT;
