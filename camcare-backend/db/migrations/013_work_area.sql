-- Where a provider works: a base on the map and how far they travel from it, instead of a list of districts.
-- A provider who has not set a base yet keeps their districts, so nobody disappears from search.
-- Run once on a database that has 012: psql -v ON_ERROR_STOP=1 -f 013_work_area.sql
BEGIN;

CREATE TABLE provider_work_areas (
  provider_id uuid PRIMARY KEY REFERENCES provider_profiles (user_id),
  latitude    numeric(9,6) NOT NULL CHECK (latitude BETWEEN -90 AND 90),
  longitude   numeric(9,6) NOT NULL CHECK (longitude BETWEEN -180 AND 180),
  radius_km   int NOT NULL CHECK (radius_km BETWEEN 1 AND 20),
  updated_at  timestamptz NOT NULL DEFAULT now()
);
GRANT SELECT, INSERT, UPDATE, DELETE ON provider_work_areas TO camcare_app;

-- Straight-line distance between two points on the map (haversine), the same formula as MapPin.DistanceKmTo.
CREATE FUNCTION distance_km(lat1 numeric, lng1 numeric, lat2 numeric, lng2 numeric) RETURNS double precision
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
  SELECT 2 * 6371.0088 * asin(least(1, sqrt(
    power(sin(radians((lat2 - lat1)::double precision) / 2), 2)
    + cos(radians(lat1::double precision)) * cos(radians(lat2::double precision)) * power(sin(radians((lng2 - lng1)::double precision) / 2), 2))));
$$;
GRANT EXECUTE ON FUNCTION distance_km(numeric, numeric, numeric, numeric) TO camcare_app;

-- Provider search, now also by place. With p_lat and p_lng, a provider with a base is found when the place is within
-- their distance; one without a base when p_district is one of their districts (or no district is known).
-- p_anywhere also returns those who do not travel there (serves = false), for "nobody is close enough".
DROP FUNCTION search_providers(uuid, text, numeric, numeric, text, int, int);
CREATE FUNCTION search_providers(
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
GRANT EXECUTE ON FUNCTION search_providers(uuid, text, numeric, numeric, text, int, int, numeric, numeric, boolean) TO camcare_app;

COMMIT;
