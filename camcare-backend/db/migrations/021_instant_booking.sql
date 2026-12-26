-- Instant booking: a customer books a fixed-price service by paying, without waiting for the provider to accept. The provider
-- can switch it off. And when a time is paid, a price that was sent for the same time closes too (quoted to declined).
-- Safe to run more than once: psql -v ON_ERROR_STOP=1 -f 021_instant_booking.sql
BEGIN;

ALTER TABLE provider_profiles ADD COLUMN IF NOT EXISTS instant_booking boolean NOT NULL DEFAULT true;

INSERT INTO booking_status_transitions (from_status, to_status) VALUES ('quoted', 'declined') ON CONFLICT DO NOTHING;

COMMIT;
