-- CamCare migration 008: money safety. Refunds after a paid booking is cancelled, disputes ("report a problem"),
-- weekly payouts to providers, and commission on labour only (parts and materials pass through without commission).
-- New database: docker compose loads it. Existing database, keeping its data:
--   docker compose exec -T db psql -U postgres -d camcare -v ON_ERROR_STOP=1 < db/migrations/008_money_safety.sql

BEGIN;

-- Commission is taken on labour, inspection and extras only, so it can be less than the rate times the whole total.
ALTER TABLE bookings DROP CONSTRAINT bookings_money;
ALTER TABLE bookings ADD CONSTRAINT bookings_money CHECK (
  (subtotal IS NULL AND commission_rate IS NULL AND commission_amount IS NULL AND total IS NULL)
  OR (subtotal >= 0 AND total >= 0 AND commission_rate BETWEEN 0 AND 100
      AND commission_amount >= 0 AND commission_amount <= round(total * commission_rate / 100, 2)));

-- A customer can report that a paid job never happened (the provider did not come).
INSERT INTO booking_status_transitions (from_status, to_status)
SELECT 'paid', 'disputed'
WHERE NOT EXISTS (SELECT 1 FROM booking_status_transitions WHERE from_status = 'paid' AND to_status = 'disputed');

-- Disputes: the provider's side of the story and the admin's note on the decision. One open dispute per booking.
ALTER TABLE disputes
  ADD COLUMN provider_response     text CHECK (length(provider_response) <= 2000),
  ADD COLUMN provider_responded_at timestamptz,
  ADD COLUMN admin_note            text CHECK (length(admin_note) <= 1000),
  ADD CONSTRAINT disputes_reason_length CHECK (length(reason) BETWEEN 1 AND 2000);
CREATE UNIQUE INDEX disputes_one_open_uq ON disputes (booking_id) WHERE status = 'open';

-- Refunds are sent by staff (ABA, Bakong or bank) and marked as sent with the transfer reference.
ALTER TABLE refunds
  ADD COLUMN booking_id uuid REFERENCES bookings (id),
  ADD COLUMN sent_at    timestamptz,
  ADD CONSTRAINT refunds_sent CHECK (status <> 'succeeded' OR (gateway_ref IS NOT NULL AND sent_at IS NOT NULL));
UPDATE refunds r SET booking_id = p.booking_id FROM payments p WHERE p.id = r.payment_id AND r.booking_id IS NULL;
ALTER TABLE refunds ALTER COLUMN booking_id SET NOT NULL;
CREATE INDEX refunds_pending_idx ON refunds (created_at) WHERE status = 'pending';

-- One payout account per provider: which bank or wallet (ABA, Wing, ACLEDA...), the name on it, and the encrypted number.
ALTER TABLE payout_accounts
  ADD COLUMN bank_name  varchar(60) NOT NULL DEFAULT '',
  ADD COLUMN updated_at timestamptz NOT NULL DEFAULT now();
CREATE UNIQUE INDEX payout_accounts_one_per_provider_uq ON payout_accounts (provider_id);

-- Payouts are recorded when staff have sent the money, with the transfer reference and who sent it.
ALTER TABLE payouts
  ADD COLUMN reference varchar(100),
  ADD COLUMN paid_by   uuid REFERENCES users (id),
  ADD CONSTRAINT payouts_paid CHECK (status <> 'paid' OR (paid_at IS NOT NULL AND reference IS NOT NULL));

COMMIT;
