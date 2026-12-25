-- A provider can ask for another visit time. It waits here until the customer answers; the booked time stays as it is.
-- Safe to run more than once: psql -v ON_ERROR_STOP=1 -f 019_visit_time.sql
ALTER TABLE bookings ADD COLUMN IF NOT EXISTS proposed_visit_start timestamptz;
ALTER TABLE bookings ADD COLUMN IF NOT EXISTS proposed_visit_end timestamptz;
ALTER TABLE bookings ADD COLUMN IF NOT EXISTS proposed_visit_reason text;

ALTER TABLE bookings DROP CONSTRAINT IF EXISTS bookings_proposed_visit;
ALTER TABLE bookings ADD CONSTRAINT bookings_proposed_visit CHECK (
  (proposed_visit_start IS NULL) = (proposed_visit_end IS NULL)
  AND (proposed_visit_end IS NULL OR proposed_visit_end > proposed_visit_start)
  AND (proposed_visit_reason IS NULL OR (proposed_visit_start IS NOT NULL AND length(proposed_visit_reason) <= 300)));
