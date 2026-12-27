-- Marks count now: a provider with 3 marks in 30 days is paused. New customers can't find or book them until an admin has
-- looked at it; jobs they already have go on. The admin also sees warning signs, and for parts over $20 a photo of the
-- receipt is kept with the job.
-- Safe to run more than once: psql -v ON_ERROR_STOP=1 -f 026_provider_checks.sql
BEGIN;

ALTER TABLE provider_profiles ADD COLUMN IF NOT EXISTS paused_at timestamptz;

-- Each time an admin looked at a provider's marks or signs and let them go on. Older marks and signs no longer count.
CREATE TABLE IF NOT EXISTS provider_checks (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  provider_id uuid NOT NULL REFERENCES provider_profiles (user_id),
  admin_id    uuid NOT NULL REFERENCES users (id),
  note        varchar(300) NOT NULL CHECK (length(trim(note)) >= 3),
  created_at  timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS provider_checks_provider_idx ON provider_checks (provider_id, created_at DESC);

CREATE TABLE IF NOT EXISTS booking_receipts (
  attachment_id uuid PRIMARY KEY REFERENCES attachments (id),
  booking_id    uuid NOT NULL REFERENCES bookings (id),
  created_at    timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS booking_receipts_booking_idx ON booking_receipts (booking_id);

-- As in 013, without paused providers.
CREATE OR REPLACE FUNCTION search_providers(
  p_category   uuid,
  p_district   text,
  p_min_rating numeric,
  p_max_price  numeric,
  p_sort       text,
  p_limit      int,
  p_offset     int,
  p_lat        numeric DEFAULT NULL,
  p_lng        numeric DEFAULT NULL,
  p_anywhere   boolean DEFAULT false)
RETURNS TABLE (
  provider_id          uuid,
  business_name        text,
  rating_avg           numeric,
  rating_count         int,
  from_price           numeric,
  currency             char(3),
  service_count        int,
  avg_response_minutes int,
  total_count          bigint,
  distance             double precision,
  serves               boolean)
LANGUAGE sql STABLE AS $$
  WITH matching AS (
    SELECT p.user_id,
           p.business_name::text AS business_name,
           p.rating_avg,
           p.rating_count,
           p.avg_response_minutes,
           min(s.base_price) FILTER (WHERE s.booking_type = 'fixed_price') AS from_price,
           min(s.currency) AS currency,
           count(s.id)::int AS service_count
    FROM provider_profiles p
    JOIN users u ON u.id = p.user_id AND u.status = 'active'
    JOIN services s ON s.provider_id = p.user_id AND s.is_active
    JOIN categories c ON c.id = s.category_id AND c.is_active
    WHERE p.status = 'verified'
      AND p.paused_at IS NULL
      AND (p_category IS NULL OR (s.category_id = p_category AND EXISTS (
             SELECT 1 FROM provider_categories pc
             WHERE pc.provider_id = p.user_id AND pc.category_id = p_category AND pc.status = 'approved')))
      AND (p_min_rating IS NULL OR p.rating_avg >= p_min_rating)
    GROUP BY p.user_id, p.business_name, p.rating_avg, p.rating_count, p.avg_response_minutes
  ), placed AS (
    SELECT m.*, distance_km(w.latitude, w.longitude, p_lat, p_lng) AS distance,
           CASE
             WHEN p_lat IS NOT NULL AND w.provider_id IS NOT NULL THEN distance_km(w.latitude, w.longitude, p_lat, p_lng) <= w.radius_km
             WHEN p_district IS NOT NULL THEN EXISTS (
               SELECT 1 FROM service_areas a WHERE a.provider_id = m.user_id AND lower(a.district) = lower(p_district))
             ELSE true
           END AS serves
    FROM matching m
    LEFT JOIN provider_work_areas w ON w.provider_id = m.user_id
  ), filtered AS (
    SELECT * FROM placed
    WHERE (serves OR p_anywhere)
      AND (p_max_price IS NULL OR (from_price IS NOT NULL AND from_price <= p_max_price))
  )
  SELECT f.user_id, f.business_name, f.rating_avg, f.rating_count, f.from_price, f.currency, f.service_count,
         f.avg_response_minutes, count(*) OVER () AS total_count, f.distance, f.serves
  FROM filtered f
  ORDER BY
    CASE WHEN p_sort = 'price' THEN f.from_price END ASC NULLS LAST,
    CASE WHEN p_sort = 'response' THEN f.avg_response_minutes END ASC NULLS LAST,
    CASE WHEN p_sort = 'distance' THEN f.distance END ASC NULLS LAST,
    f.rating_avg DESC,
    f.rating_count DESC,
    f.user_id
  LIMIT least(greatest(coalesce(p_limit, 20), 1), 50)
  OFFSET greatest(coalesce(p_offset, 0), 0);
$$;

DO $$
BEGIN
  IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'camcare_app') THEN
    GRANT SELECT, INSERT ON provider_checks, booking_receipts TO camcare_app;
  END IF;
END $$;

COMMIT;
