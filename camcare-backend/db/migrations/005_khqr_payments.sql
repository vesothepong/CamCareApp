-- CamCare migration 005: KHQR payments.
-- A KHQR payment keeps the code the customer scans, its MD5 (how Bakong identifies the transfer) and when the code expires.
-- Apply after 004_customer_profiles.sql:  psql -v ON_ERROR_STOP=1 -f db/migrations/005_khqr_payments.sql <database>

ALTER TABLE payments
  ADD COLUMN qr_payload text,
  ADD COLUMN qr_md5     char(32),
  ADD COLUMN expires_at timestamptz,
  ADD CONSTRAINT payments_khqr_fields CHECK (method <> 'khqr' OR (qr_payload IS NOT NULL AND qr_md5 IS NOT NULL AND expires_at IS NOT NULL));

CREATE UNIQUE INDEX payments_qr_md5_uq ON payments (qr_md5) WHERE qr_md5 IS NOT NULL;

-- A booking is paid at most once.
CREATE UNIQUE INDEX payments_one_success_uq ON payments (booking_id) WHERE status = 'succeeded';

-- Pending payments are what the background checker reads.
CREATE INDEX payments_pending_idx ON payments (created_at) WHERE status = 'pending';

-- A new payment needs a booking that waits for payment, and the exact agreed total in the booking currency.
CREATE OR REPLACE FUNCTION payment_before_insert() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE v_total numeric(12,2); v_currency char(3); v_status booking_status;
BEGIN
  SELECT total, currency, status INTO v_total, v_currency, v_status FROM bookings WHERE id = NEW.booking_id;
  IF v_status IS DISTINCT FROM 'payment_pending' THEN
    RAISE EXCEPTION 'booking % is not waiting for payment', NEW.booking_id USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  IF v_total IS NULL OR NEW.amount <> v_total OR NEW.currency <> v_currency THEN
    RAISE EXCEPTION 'payment % % does not match the booking total % %', NEW.amount, NEW.currency, v_total, v_currency USING ERRCODE = 'check_violation';
  END IF;
  IF NEW.status <> 'pending' THEN
    RAISE EXCEPTION 'a payment starts as pending' USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  RETURN NEW;
END $$;

-- What was charged never changes, and the status only moves forward.
CREATE FUNCTION payment_before_update() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.booking_id <> OLD.booking_id OR NEW.amount <> OLD.amount OR NEW.currency <> OLD.currency OR NEW.method <> OLD.method
     OR NEW.gateway <> OLD.gateway OR NEW.idempotency_key <> OLD.idempotency_key
     OR NEW.qr_payload IS DISTINCT FROM OLD.qr_payload OR NEW.qr_md5 IS DISTINCT FROM OLD.qr_md5 OR NEW.expires_at IS DISTINCT FROM OLD.expires_at THEN
    RAISE EXCEPTION 'the details of payment % cannot change', OLD.id USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  IF NEW.status <> OLD.status AND NOT (
       (OLD.status = 'pending' AND NEW.status IN ('succeeded', 'failed'))
    OR (OLD.status = 'succeeded' AND NEW.status IN ('refunded', 'partially_refunded'))
    OR (OLD.status = 'partially_refunded' AND NEW.status = 'refunded')) THEN
    RAISE EXCEPTION 'payment % cannot move from % to %', OLD.id, OLD.status, NEW.status USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  IF OLD.status = 'succeeded' AND (NEW.paid_at IS DISTINCT FROM OLD.paid_at OR NEW.gateway_ref IS DISTINCT FROM OLD.gateway_ref) THEN
    RAISE EXCEPTION 'a succeeded payment keeps its reference and time' USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  RETURN NEW;
END $$;

CREATE TRIGGER payments_before_update BEFORE UPDATE ON payments FOR EACH ROW EXECUTE FUNCTION payment_before_update();
