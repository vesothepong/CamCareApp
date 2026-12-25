-- Remembers who cancelled a booking, so the customer is told when it was the provider and is shown other providers.
-- Older cancelled bookings are filled in from the audit log.
-- Safe to run more than once: psql -v ON_ERROR_STOP=1 -f 018_cancelled_by.sql
ALTER TABLE bookings ADD COLUMN IF NOT EXISTS cancelled_by uuid REFERENCES users (id);

UPDATE bookings b
SET cancelled_by = a.actor_id
FROM audit_logs a
WHERE b.cancelled_by IS NULL
  AND b.status IN ('cancelled', 'refunded')
  AND a.entity_id = b.id
  AND a.entity_type = 'booking'
  AND a.action IN ('booking.cancelled', 'booking.cancelled_after_payment', 'booking.cancelled_by_provider_after_payment')
  AND a.actor_id IN (b.customer_id, b.provider_id);
