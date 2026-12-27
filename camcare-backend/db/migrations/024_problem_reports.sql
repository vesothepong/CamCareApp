-- Report a problem: after the payment a provider cannot simply cancel. They say what is wrong, with a photo; the customer is
-- asked if it is right; an admin decides when the two don't agree or the customer doesn't answer within 24 hours. A job that
-- fails because of the provider is a mark on their record. And after every job the customer says whether they paid anything
-- outside CamCare, which only admins see.
-- Safe to run more than once: psql -v ON_ERROR_STOP=1 -f 024_problem_reports.sql
BEGIN;

-- A settled problem ends like any cancelled job, with its refund.
INSERT INTO booking_status_transitions (from_status, to_status) VALUES ('disputed', 'cancelled') ON CONFLICT DO NOTHING;

-- kind is set when the provider reported it; the customer's own reports have none.
ALTER TABLE disputes
  ADD COLUMN IF NOT EXISTS kind                  varchar(20),
  ADD COLUMN IF NOT EXISTS answer_by             timestamptz,
  ADD COLUMN IF NOT EXISTS customer_agreed       boolean,
  ADD COLUMN IF NOT EXISTS customer_response     text,
  ADD COLUMN IF NOT EXISTS customer_responded_at timestamptz,
  ADD COLUMN IF NOT EXISTS fault                 varchar(10);
ALTER TABLE disputes DROP CONSTRAINT IF EXISTS disputes_provider_report;
ALTER TABLE disputes ADD CONSTRAINT disputes_provider_report CHECK (
  (kind IS NULL AND answer_by IS NULL AND customer_agreed IS NULL AND customer_response IS NULL AND customer_responded_at IS NULL AND fault IS NULL)
  OR (kind IN ('cant_repair', 'customer_absent') AND answer_by IS NOT NULL
      AND (customer_agreed IS NULL) = (customer_responded_at IS NULL)
      AND (customer_agreed IS DISTINCT FROM false OR coalesce(length(customer_response), 0) BETWEEN 10 AND 2000)
      AND (status = 'open') = (fault IS NULL)
      AND (fault IS NULL OR fault IN ('provider', 'nobody', 'customer'))));
CREATE INDEX IF NOT EXISTS dispute_evidence_dispute_idx ON dispute_evidence (dispute_id);

-- One mark per job at most. Marks are kept for good; what counts is how many there are in a month.
CREATE TABLE IF NOT EXISTS provider_marks (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  provider_id uuid NOT NULL REFERENCES provider_profiles (user_id),
  booking_id  uuid NOT NULL UNIQUE REFERENCES bookings (id),
  dispute_id  uuid REFERENCES disputes (id),
  reason      varchar(20) NOT NULL CHECK (reason IN ('cant_do', 'decided')),
  created_by  uuid NOT NULL REFERENCES users (id),
  created_at  timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS provider_marks_provider_idx ON provider_marks (provider_id, created_at);

CREATE TABLE IF NOT EXISTS outside_payments (
  booking_id uuid PRIMARY KEY REFERENCES bookings (id),
  paid       boolean NOT NULL,
  amount     numeric(12,2) CHECK (amount > 0),
  note       varchar(200),
  created_at timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT outside_payments_details CHECK (paid = (amount IS NOT NULL) AND (paid OR note IS NULL))
);

DO $$
BEGIN
  IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'camcare_app') THEN
    GRANT SELECT, INSERT ON provider_marks, outside_payments TO camcare_app;
    GRANT SELECT, INSERT, UPDATE ON extra_works TO camcare_app;
  END IF;
END $$;

COMMIT;
