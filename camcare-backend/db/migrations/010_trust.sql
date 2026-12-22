-- Step 2, trust: provider photos, review moderation with a reason, and reports between the two sides of a booking.
-- Run once on a database that has 009: psql -v ON_ERROR_STOP=1 -f 010_trust.sql
BEGIN;

-- ---------- Provider photos ----------
-- One profile photo and up to 8 photos of past work. The files live in object storage; only their keys are here.
CREATE TABLE provider_photos (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  provider_id uuid NOT NULL REFERENCES provider_profiles (user_id) ON DELETE CASCADE,
  kind        varchar(10) NOT NULL CHECK (kind IN ('profile', 'work')),
  file_key    varchar(255) NOT NULL UNIQUE,
  mime_type   varchar(20) NOT NULL CHECK (mime_type IN ('image/jpeg', 'image/png')),
  size_bytes  int NOT NULL CHECK (size_bytes BETWEEN 1 AND 5242880),
  caption     varchar(120),
  created_at  timestamptz NOT NULL DEFAULT now()
);

CREATE UNIQUE INDEX provider_photos_one_profile ON provider_photos (provider_id) WHERE kind = 'profile';
CREATE INDEX provider_photos_provider_idx ON provider_photos (provider_id, kind, created_at);

-- At most 8 work photos per provider, even if two uploads arrive at once (the row lock on the profile serialises them).
CREATE FUNCTION provider_photos_limit() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.kind = 'work' THEN
    PERFORM 1 FROM provider_profiles WHERE user_id = NEW.provider_id FOR UPDATE;
    IF (SELECT count(*) FROM provider_photos WHERE provider_id = NEW.provider_id AND kind = 'work') >= 8 THEN
      RAISE EXCEPTION 'A provider can show at most 8 work photos' USING ERRCODE = 'check_violation';
    END IF;
  END IF;
  RETURN NEW;
END $$;

CREATE TRIGGER provider_photos_limit BEFORE INSERT ON provider_photos FOR EACH ROW EXECUTE FUNCTION provider_photos_limit();

-- ---------- Review moderation ----------
-- A hidden review keeps why it was hidden, by whom and when. Hidden reviews already leave the rating (refresh_provider_rating).
ALTER TABLE reviews
  ADD COLUMN hidden_reason varchar(300),
  ADD COLUMN hidden_by     uuid REFERENCES users (id),
  ADD COLUMN hidden_at     timestamptz;

UPDATE reviews SET hidden_reason = 'Hidden before reasons were recorded', hidden_at = created_at
WHERE is_hidden AND hidden_reason IS NULL;

ALTER TABLE reviews ADD CONSTRAINT reviews_hidden_details CHECK (
  (NOT is_hidden AND hidden_reason IS NULL AND hidden_by IS NULL AND hidden_at IS NULL)
  OR (is_hidden AND hidden_reason IS NOT NULL AND hidden_at IS NOT NULL));

-- ---------- Reports ----------
-- One side of a booking reports the other (a no-show, rudeness, a safety worry, asking to pay outside the app),
-- or a provider reports a review of their work. An admin closes each report with an outcome and a note.
CREATE TABLE reports (
  id               uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  reporter_id      uuid NOT NULL REFERENCES users (id),
  reported_user_id uuid NOT NULL REFERENCES users (id),
  booking_id       uuid NOT NULL REFERENCES bookings (id),
  review_id        uuid REFERENCES reviews (id),
  reason           varchar(20) NOT NULL CHECK (reason IN
                     ('no_show', 'late', 'rude', 'unsafe', 'unfair_price', 'pay_outside', 'fake_review', 'abusive_review', 'other')),
  details          varchar(1000),
  status           varchar(10) NOT NULL DEFAULT 'open' CHECK (status IN ('open', 'closed')),
  outcome          varchar(20) CHECK (outcome IN ('no_action', 'warned', 'suspended', 'review_hidden')),
  decision_note    varchar(500),
  decided_by       uuid REFERENCES users (id),
  decided_at       timestamptz,
  created_at       timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT reports_not_self CHECK (reporter_id <> reported_user_id),
  CONSTRAINT reports_other_needs_details CHECK (reason <> 'other' OR details IS NOT NULL),
  CONSTRAINT reports_review_reasons CHECK (
    (review_id IS NULL AND reason NOT IN ('fake_review', 'abusive_review'))
    OR (review_id IS NOT NULL AND reason IN ('fake_review', 'abusive_review', 'other'))),
  CONSTRAINT reports_hidden_needs_review CHECK (outcome IS DISTINCT FROM 'review_hidden' OR review_id IS NOT NULL),
  CONSTRAINT reports_decided CHECK (
    (status = 'open' AND outcome IS NULL AND decision_note IS NULL AND decided_by IS NULL AND decided_at IS NULL)
    OR (status = 'closed' AND outcome IS NOT NULL AND decision_note IS NOT NULL AND decided_by IS NOT NULL AND decided_at IS NOT NULL))
);

-- One open report per person per booking (and per review): reporting again adds nothing until an admin has looked.
CREATE UNIQUE INDEX reports_one_open ON reports (reporter_id, booking_id, coalesce(review_id, '00000000-0000-0000-0000-000000000000'::uuid))
  WHERE status = 'open';
CREATE INDEX reports_status_idx ON reports (status, created_at);
CREATE INDEX reports_reported_idx ON reports (reported_user_id);
CREATE INDEX reports_reporter_idx ON reports (reporter_id, created_at);

GRANT SELECT, INSERT, UPDATE, DELETE ON provider_photos TO camcare_app;
GRANT SELECT, INSERT, UPDATE ON reports TO camcare_app;

COMMIT;
