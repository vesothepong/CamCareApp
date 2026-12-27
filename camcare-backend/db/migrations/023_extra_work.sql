-- Extra work: at the customer's home the provider finds a different problem and asks a price for it. The customer pays it
-- in the app, or keeps only the first job. An extra has its own payment; once paid it is added to the booking's total.
-- Safe to run more than once: psql -v ON_ERROR_STOP=1 -f 023_extra_work.sql
BEGIN;

CREATE TABLE IF NOT EXISTS extra_works (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  booking_id        uuid NOT NULL REFERENCES bookings (id),
  description       varchar(300) NOT NULL CHECK (length(trim(description)) >= 5),
  labor_amount      numeric(12,2) NOT NULL CHECK (labor_amount >= 0),
  parts_amount      numeric(12,2) NOT NULL CHECK (parts_amount >= 0),
  currency          char(3) NOT NULL DEFAULT 'USD' CHECK (currency = upper(currency)),
  status            varchar(12) NOT NULL DEFAULT 'asked' CHECK (status IN ('asked', 'paid', 'declined', 'withdrawn')),
  commission_amount numeric(12,2) CHECK (commission_amount >= 0),
  created_at        timestamptz NOT NULL DEFAULT now(),
  closed_at         timestamptz,
  CONSTRAINT extra_works_amount CHECK (labor_amount + parts_amount > 0),
  CONSTRAINT extra_works_paid CHECK ((status = 'paid') = (commission_amount IS NOT NULL)),
  CONSTRAINT extra_works_closed CHECK ((status = 'asked') = (closed_at IS NULL))
);
CREATE INDEX IF NOT EXISTS extra_works_booking_idx ON extra_works (booking_id);
-- One question at a time.
CREATE UNIQUE INDEX IF NOT EXISTS extra_works_one_open_uq ON extra_works (booking_id) WHERE status = 'asked';

-- What was asked never changes, and an answer is final.
CREATE OR REPLACE FUNCTION extra_work_before_update() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.booking_id <> OLD.booking_id OR NEW.description <> OLD.description OR NEW.labor_amount <> OLD.labor_amount
     OR NEW.parts_amount <> OLD.parts_amount OR NEW.currency <> OLD.currency OR OLD.status <> 'asked' THEN
    RAISE EXCEPTION 'extra work % cannot change', OLD.id USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  IF NEW.status = 'paid' AND NOT EXISTS (SELECT 1 FROM payments WHERE extra_work_id = NEW.id AND status = 'succeeded') THEN
    RAISE EXCEPTION 'extra work % cannot be paid without a succeeded payment', OLD.id USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS extra_works_before_update ON extra_works;
CREATE TRIGGER extra_works_before_update BEFORE UPDATE ON extra_works FOR EACH ROW EXECUTE FUNCTION extra_work_before_update();

-- A payment is for the job, or for one extra of it. Each is paid at most once.
ALTER TABLE payments ADD COLUMN IF NOT EXISTS extra_work_id uuid REFERENCES extra_works (id);
DROP INDEX IF EXISTS payments_one_success_uq;
CREATE UNIQUE INDEX payments_one_success_uq ON payments (booking_id) WHERE status = 'succeeded' AND extra_work_id IS NULL;
CREATE UNIQUE INDEX IF NOT EXISTS payments_one_success_extra_uq ON payments (extra_work_id) WHERE status = 'succeeded' AND extra_work_id IS NOT NULL;

CREATE OR REPLACE FUNCTION payment_before_insert() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE v_total numeric(12,2); v_currency char(3); v_status booking_status;
BEGIN
  IF NEW.status <> 'pending' THEN
    RAISE EXCEPTION 'a payment starts as pending' USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  IF NEW.extra_work_id IS NOT NULL THEN
    SELECT e.labor_amount + e.parts_amount, e.currency, b.status INTO v_total, v_currency, v_status
      FROM extra_works e JOIN bookings b ON b.id = e.booking_id
     WHERE e.id = NEW.extra_work_id AND e.booking_id = NEW.booking_id AND e.status = 'asked';
    IF v_status IS DISTINCT FROM 'in_progress' THEN
      RAISE EXCEPTION 'extra work % is not waiting for payment', NEW.extra_work_id USING ERRCODE = 'integrity_constraint_violation';
    END IF;
  ELSE
    SELECT total, currency, status INTO v_total, v_currency, v_status FROM bookings WHERE id = NEW.booking_id;
    IF v_status IS DISTINCT FROM 'payment_pending' THEN
      RAISE EXCEPTION 'booking % is not waiting for payment', NEW.booking_id USING ERRCODE = 'integrity_constraint_violation';
    END IF;
  END IF;
  IF v_total IS NULL OR NEW.amount <> v_total OR NEW.currency <> v_currency THEN
    RAISE EXCEPTION 'payment % % does not match the % % due', NEW.amount, NEW.currency, v_total, v_currency USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END $$;

CREATE OR REPLACE FUNCTION payment_extra_is_fixed() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.extra_work_id IS DISTINCT FROM OLD.extra_work_id THEN
    RAISE EXCEPTION 'the details of payment % cannot change', OLD.id USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS payments_extra_is_fixed ON payments;
CREATE TRIGGER payments_extra_is_fixed BEFORE UPDATE OF extra_work_id ON payments FOR EACH ROW EXECUTE FUNCTION payment_extra_is_fixed();

-- The card in the chat: posted by the provider, about a booking of the same two people.
ALTER TABLE messages ADD COLUMN IF NOT EXISTS extra_work_id uuid REFERENCES extra_works (id);
CREATE OR REPLACE FUNCTION message_extra_matches() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.extra_work_id IS NOT NULL AND NOT EXISTS (
       SELECT 1 FROM conversations c JOIN bookings b ON b.customer_id = c.customer_id AND b.provider_id = c.provider_id
         JOIN extra_works e ON e.booking_id = b.id
        WHERE c.id = NEW.conversation_id AND e.id = NEW.extra_work_id AND NEW.sender_id = b.provider_id) THEN
    RAISE EXCEPTION 'extra work % does not belong to conversation %', NEW.extra_work_id, NEW.conversation_id
      USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS messages_extra_matches ON messages;
CREATE TRIGGER messages_extra_matches BEFORE INSERT OR UPDATE OF extra_work_id, conversation_id, sender_id ON messages
  FOR EACH ROW EXECUTE FUNCTION message_extra_matches();

COMMIT;
