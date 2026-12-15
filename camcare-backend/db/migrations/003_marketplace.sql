-- CamCare migration 003: core marketplace (Phase 7).
-- Apply after 002_auth.sql:  psql -v ON_ERROR_STOP=1 -f db/migrations/003_marketplace.sql <database>

-- When did the booking enter its current status? Used by the timeout job (unanswered requests, unpaid holds, auto-confirm).
ALTER TABLE bookings ADD COLUMN status_changed_at timestamptz NOT NULL DEFAULT now();

CREATE OR REPLACE FUNCTION booking_before_update() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  NEW.updated_at := now();
  IF NEW.status IS DISTINCT FROM OLD.status THEN
    IF NOT EXISTS (SELECT 1 FROM booking_status_transitions
                   WHERE from_status = OLD.status AND to_status = NEW.status) THEN
      RAISE EXCEPTION 'illegal booking status change % -> %', OLD.status, NEW.status USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF NEW.status = 'payment_pending' AND NEW.total IS NULL THEN
      RAISE EXCEPTION 'a booking needs an agreed total before it can wait for payment' USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF NEW.status = 'paid' AND NOT EXISTS (SELECT 1 FROM payments WHERE booking_id = NEW.id AND status = 'succeeded') THEN
      RAISE EXCEPTION 'a booking cannot be paid without a succeeded payment' USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    NEW.status_changed_at := now();
  END IF;
  -- Every update bumps the version, so the application can detect lost updates (optimistic locking).
  NEW.row_version := OLD.row_version + 1;
  RETURN NEW;
END $$;

-- Quotation amounts carry their currency, so a version and its lines can be rebuilt without guessing.
ALTER TABLE quotation_versions   ADD COLUMN currency char(3) NOT NULL DEFAULT 'USD' CHECK (currency = upper(currency));
ALTER TABLE quotation_line_items ADD COLUMN currency char(3) NOT NULL DEFAULT 'USD' CHECK (currency = upper(currency));

CREATE OR REPLACE FUNCTION guard_quotation_version() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF TG_OP = 'DELETE' THEN
    RAISE EXCEPTION 'quotation versions cannot be deleted' USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  IF NEW.quotation_id IS DISTINCT FROM OLD.quotation_id
     OR NEW.version_no IS DISTINCT FROM OLD.version_no
     OR NEW.total IS DISTINCT FROM OLD.total
     OR NEW.currency IS DISTINCT FROM OLD.currency
     OR NEW.valid_until IS DISTINCT FROM OLD.valid_until
     OR NEW.note IS DISTINCT FROM OLD.note
     OR NEW.supersedes_id IS DISTINCT FROM OLD.supersedes_id THEN
    RAISE EXCEPTION 'quotation version % is immutable; create a new version instead', OLD.id USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  RETURN NEW;
END $$;

-- Search, availability and timeout queries.
CREATE INDEX services_provider_active_idx ON services (provider_id) WHERE is_active;
CREATE INDEX service_areas_district_idx ON service_areas (district, provider_id);
CREATE INDEX bookings_timeouts_idx ON bookings (status, status_changed_at)
  WHERE status IN ('requested', 'payment_pending', 'awaiting_confirmation', 'accepted', 'inspection_scheduled', 'quoted');
CREATE INDEX bookings_holding_idx ON bookings (provider_id, scheduled_start)
  WHERE status IN ('payment_pending', 'paid', 'in_progress', 'awaiting_confirmation');

-- A quotation can propose the time of the job. When the customer accepts, that time becomes the booking's slot.
ALTER TABLE quotation_versions
  ADD COLUMN proposed_start timestamptz,
  ADD COLUMN proposed_end   timestamptz,
  ADD CONSTRAINT quotation_versions_slot CHECK ((proposed_start IS NULL) = (proposed_end IS NULL)
                                               AND (proposed_end IS NULL OR proposed_end > proposed_start));

-- Provider search (use case UC-02). Only verified, active providers with an active service in an active category appear.
-- from_price is the lowest fixed price among the matching services, or NULL when they are all priced by quotation.
CREATE FUNCTION search_providers(
  p_category   uuid,
  p_district   text,
  p_min_rating numeric,
  p_max_price  numeric,
  p_sort       text,
  p_limit      int,
  p_offset     int)
RETURNS TABLE (
  provider_id          uuid,
  business_name        text,
  rating_avg           numeric,
  rating_count         int,
  from_price           numeric,
  currency             char(3),
  service_count        int,
  avg_response_minutes int,
  total_count          bigint)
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
      AND (p_district IS NULL OR EXISTS (
             SELECT 1 FROM service_areas a WHERE a.provider_id = p.user_id AND lower(a.district) = lower(p_district)))
      AND (p_min_rating IS NULL OR p.rating_avg >= p_min_rating)
    GROUP BY p.user_id, p.business_name, p.rating_avg, p.rating_count, p.avg_response_minutes
  ), filtered AS (
    SELECT * FROM matching
    WHERE p_max_price IS NULL OR (from_price IS NOT NULL AND from_price <= p_max_price)
  )
  SELECT f.user_id, f.business_name, f.rating_avg, f.rating_count, f.from_price, f.currency, f.service_count,
         f.avg_response_minutes, count(*) OVER () AS total_count
  FROM filtered f
  ORDER BY
    CASE WHEN p_sort = 'price' THEN f.from_price END ASC NULLS LAST,
    CASE WHEN p_sort = 'response' THEN f.avg_response_minutes END ASC NULLS LAST,
    f.rating_avg DESC,
    f.rating_count DESC,
    f.user_id
  LIMIT least(greatest(coalesce(p_limit, 20), 1), 50)
  OFFSET greatest(coalesce(p_offset, 0), 0);
$$;

GRANT EXECUTE ON FUNCTION search_providers(uuid, text, numeric, numeric, text, int, int) TO camcare_app;
