-- The provider doesn't come. Before the job they say "I'm coming", so the customer hears early when nobody has said it. After
-- the job's time the customer can say that nobody came: the provider has 2 hours to answer, then the money goes back. Not
-- coming counts double on the provider's record.
-- Safe to run more than once: psql -v ON_ERROR_STOP=1 -f 028_nobody_came.sql
BEGIN;

-- When the provider said they are coming.
ALTER TABLE bookings ADD COLUMN IF NOT EXISTS provider_confirmed_at timestamptz;

-- 'nobody_came' is reported by the customer and answered by the provider, in provider_response. An admin can also find that
-- the job was done: then it is released, and it was nobody's fault.
ALTER TABLE disputes DROP CONSTRAINT IF EXISTS disputes_provider_report;
ALTER TABLE disputes ADD CONSTRAINT disputes_provider_report CHECK (
  (kind IS NULL AND answer_by IS NULL AND customer_agreed IS NULL AND customer_response IS NULL AND customer_responded_at IS NULL AND fault IS NULL)
  OR (kind IN ('cant_repair', 'customer_absent') AND answer_by IS NOT NULL
      AND (customer_agreed IS NULL) = (customer_responded_at IS NULL)
      AND (customer_agreed IS DISTINCT FROM false OR coalesce(length(customer_response), 0) BETWEEN 10 AND 2000)
      AND (status = 'open') = (fault IS NULL)
      AND (fault IS NULL OR fault IN ('provider', 'nobody', 'customer')))
  OR (kind = 'nobody_came' AND answer_by IS NOT NULL
      AND customer_agreed IS NULL AND customer_response IS NULL AND customer_responded_at IS NULL
      AND (fault IS NULL) = (status = 'open' OR decision = 'release')
      AND (fault IS NULL OR fault IN ('provider', 'nobody', 'customer'))));

ALTER TABLE provider_marks ADD COLUMN IF NOT EXISTS points smallint NOT NULL DEFAULT 1;
ALTER TABLE provider_marks DROP CONSTRAINT IF EXISTS provider_marks_points;
ALTER TABLE provider_marks ADD CONSTRAINT provider_marks_points CHECK (points BETWEEN 1 AND 2);
ALTER TABLE provider_marks DROP CONSTRAINT IF EXISTS provider_marks_reason_check;
ALTER TABLE provider_marks ADD CONSTRAINT provider_marks_reason_check CHECK (reason IN ('cant_do', 'decided', 'no_show'));

COMMIT;
