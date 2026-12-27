-- A low rating (1 to 3 stars) says what went wrong. Older reviews have no reasons and stay as they are, so the rule that a
-- low rating needs one is the application's; the database only keeps the list clean.
-- Safe to run more than once: psql -v ON_ERROR_STOP=1 -f 025_review_reasons.sql
BEGIN;

ALTER TABLE reviews ADD COLUMN IF NOT EXISTS reasons text[] NOT NULL DEFAULT '{}';
ALTER TABLE reviews DROP CONSTRAINT IF EXISTS reviews_reasons;
ALTER TABLE reviews ADD CONSTRAINT reviews_reasons CHECK (
  reasons <@ ARRAY['late', 'poor_work', 'rude', 'mess', 'price', 'other']
  AND cardinality(reasons) <= 6
  AND (rating <= 3 OR cardinality(reasons) = 0));

COMMIT;
