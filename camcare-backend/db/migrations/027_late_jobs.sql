-- Jobs nobody closed: a paid job that was never started, or never marked done, no longer stays open for ever. The provider
-- is reminded, then the customer is asked if the job was done, and without an answer an admin decides about the money.
-- Safe to run more than once: psql -v ON_ERROR_STOP=1 -f 027_late_jobs.sql
BEGIN;

-- When the customer was asked. Cleared when the provider starts the job or marks it done after all.
ALTER TABLE bookings ADD COLUMN IF NOT EXISTS done_asked_at timestamptz;
CREATE INDEX IF NOT EXISTS bookings_late_jobs_idx ON bookings (scheduled_start) WHERE status IN ('paid', 'in_progress');

COMMIT;
