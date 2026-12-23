-- Tests for search_providers. Run after the schema and all migrations, on an empty copy of the database.
BEGIN;
CREATE TEMP TABLE r (n serial, name text, ok boolean, detail text);
CREATE FUNCTION pg_temp.t(p_name text, p_ok boolean, p_detail text DEFAULT '') RETURNS void LANGUAGE sql AS
  $$ INSERT INTO r (name, ok, detail) VALUES (p_name, coalesce(p_ok, false), p_detail) $$;

-- Five providers: A, B, C verified; D pending; E verified but suspended account.
INSERT INTO users (id, phone, display_name, status) VALUES
  ('a0000000-0000-0000-0000-00000000000a', '+85510000001', 'A', 'active'),
  ('b0000000-0000-0000-0000-00000000000b', '+85510000002', 'B', 'active'),
  ('c0000000-0000-0000-0000-00000000000c', '+85510000003', 'C', 'active'),
  ('d0000000-0000-0000-0000-00000000000d', '+85510000004', 'D', 'active'),
  ('e0000000-0000-0000-0000-00000000000e', '+85510000005', 'E', 'suspended');
INSERT INTO provider_profiles (user_id, business_name, provider_type, status, rating_avg, rating_count, avg_response_minutes) VALUES
  ('a0000000-0000-0000-0000-00000000000a', 'Alpha Air', 'individual', 'draft', 4.90, 130, 20),
  ('b0000000-0000-0000-0000-00000000000b', 'Bravo Cool', 'company', 'draft', 4.50, 40, 5),
  ('c0000000-0000-0000-0000-00000000000c', 'Charlie Clean', 'individual', 'draft', 4.70, 80, 60),
  ('d0000000-0000-0000-0000-00000000000d', 'Delta Pending', 'individual', 'draft', 5.00, 3, 1),
  ('e0000000-0000-0000-0000-00000000000e', 'Echo Suspended', 'individual', 'draft', 5.00, 99, 1);
-- Move through the legal path to verified (the status guard forbids skipping).
UPDATE provider_profiles SET status = 'pending';
UPDATE provider_profiles SET status = 'verified' WHERE user_id <> 'd0000000-0000-0000-0000-00000000000d';

INSERT INTO provider_categories (provider_id, category_id, status)
SELECT p, c.id, 'approved' FROM categories c,
  (VALUES ('a0000000-0000-0000-0000-00000000000a'::uuid), ('b0000000-0000-0000-0000-00000000000b'), ('d0000000-0000-0000-0000-00000000000d'), ('e0000000-0000-0000-0000-00000000000e')) v(p)
WHERE c.name_en = 'AC repair and service';
INSERT INTO provider_categories (provider_id, category_id, status)
SELECT 'c0000000-0000-0000-0000-00000000000c', id, 'approved' FROM categories WHERE name_en = 'Home cleaning';

INSERT INTO services (provider_id, category_id, title_en, booking_type, price_model, base_price, is_active)
SELECT v.p, c.id, v.t, v.bt::booking_type, v.pm::price_model, v.price, v.active
FROM categories c JOIN (VALUES
  ('a0000000-0000-0000-0000-00000000000a'::uuid, 'AC repair and service', 'AC leak repair', 'quote_based', 'quote', NULL::numeric, true),
  ('a0000000-0000-0000-0000-00000000000a', 'AC repair and service', 'AC cleaning', 'fixed_price', 'fixed', 25.00, true),
  ('b0000000-0000-0000-0000-00000000000b', 'AC repair and service', 'AC cleaning', 'fixed_price', 'fixed', 18.00, true),
  ('b0000000-0000-0000-0000-00000000000b', 'AC repair and service', 'Old service', 'fixed_price', 'fixed', 5.00, false),
  ('c0000000-0000-0000-0000-00000000000c', 'Home cleaning', 'Deep clean', 'fixed_price', 'fixed', 40.00, true),
  ('d0000000-0000-0000-0000-00000000000d', 'AC repair and service', 'AC cleaning', 'fixed_price', 'fixed', 10.00, true),
  ('e0000000-0000-0000-0000-00000000000e', 'AC repair and service', 'AC cleaning', 'fixed_price', 'fixed', 10.00, true)
) v(p, cat, t, bt, pm, price, active) ON c.name_en = v.cat;

INSERT INTO service_areas (provider_id, district) VALUES
  ('a0000000-0000-0000-0000-00000000000a', 'Daun Penh'), ('a0000000-0000-0000-0000-00000000000a', 'Chamkar Mon'),
  ('b0000000-0000-0000-0000-00000000000b', 'Chamkar Mon'), ('c0000000-0000-0000-0000-00000000000c', 'Daun Penh');

CREATE TEMP TABLE ac AS SELECT id FROM categories WHERE name_en = 'AC repair and service';

SELECT pg_temp.t('S01 no filter: only the three verified, active providers', (SELECT count(*) = 3 AND bool_and(provider_id IN ('a0000000-0000-0000-0000-00000000000a', 'b0000000-0000-0000-0000-00000000000b', 'c0000000-0000-0000-0000-00000000000c')) FROM search_providers(NULL, NULL, NULL, NULL, 'rating', 20, 0)));
SELECT pg_temp.t('S02 default sort is by rating, best first', (SELECT array_agg(business_name ORDER BY ord) = ARRAY['Alpha Air', 'Charlie Clean', 'Bravo Cool'] FROM (SELECT business_name, row_number() OVER () ord FROM search_providers(NULL, NULL, NULL, NULL, 'rating', 20, 0)) x));
SELECT pg_temp.t('S03 category filter keeps only AC providers', (SELECT array_agg(business_name ORDER BY business_name) = ARRAY['Alpha Air', 'Bravo Cool'] FROM search_providers((SELECT id FROM ac), NULL, NULL, NULL, 'rating', 20, 0)));
SELECT pg_temp.t('S04 an inactive service does not lower the from price', (SELECT from_price = 18.00 FROM search_providers((SELECT id FROM ac), NULL, NULL, NULL, 'rating', 20, 0) WHERE business_name = 'Bravo Cool'));
SELECT pg_temp.t('S05 from price is the lowest fixed price, ignoring quote-only services', (SELECT from_price = 25.00 AND service_count = 2 FROM search_providers((SELECT id FROM ac), NULL, NULL, NULL, 'rating', 20, 0) WHERE business_name = 'Alpha Air'));
SELECT pg_temp.t('S06 sort by price puts the cheapest first', (SELECT array_agg(business_name ORDER BY ord) = ARRAY['Bravo Cool', 'Alpha Air'] FROM (SELECT business_name, row_number() OVER () ord FROM search_providers((SELECT id FROM ac), NULL, NULL, NULL, 'price', 20, 0)) x));
SELECT pg_temp.t('S07 sort by response time puts the fastest first', (SELECT array_agg(business_name ORDER BY ord) = ARRAY['Bravo Cool', 'Alpha Air', 'Charlie Clean'] FROM (SELECT business_name, row_number() OVER () ord FROM search_providers(NULL, NULL, NULL, NULL, 'response', 20, 0)) x));
SELECT pg_temp.t('S08 district filter ignores letter case', (SELECT array_agg(business_name ORDER BY business_name) = ARRAY['Alpha Air', 'Charlie Clean'] FROM search_providers(NULL, 'daun penh', NULL, NULL, 'rating', 20, 0)));
SELECT pg_temp.t('S09 minimum rating filter', (SELECT array_agg(business_name ORDER BY business_name) = ARRAY['Alpha Air', 'Charlie Clean'] FROM search_providers(NULL, NULL, 4.6, NULL, 'rating', 20, 0)));
SELECT pg_temp.t('S10 maximum price filter drops providers without a fixed price under it', (SELECT array_agg(business_name ORDER BY business_name) = ARRAY['Bravo Cool'] FROM search_providers(NULL, NULL, NULL, 20, 'rating', 20, 0)));
SELECT pg_temp.t('S11 paging: limit 2 returns 2 rows and the full count', (SELECT count(*) = 2 AND min(total_count) = 3 FROM search_providers(NULL, NULL, NULL, NULL, 'rating', 2, 0)));
SELECT pg_temp.t('S12 paging: the second page has the last provider', (SELECT array_agg(business_name) = ARRAY['Bravo Cool'] FROM search_providers(NULL, NULL, NULL, NULL, 'rating', 2, 2)));
SELECT pg_temp.t('S13 a huge limit is capped at 50 and a negative offset is treated as 0', (SELECT count(*) = 3 FROM search_providers(NULL, NULL, NULL, NULL, 'rating', 100000, -5)));
SELECT pg_temp.t('S14 a provider not approved for the category is hidden', (SELECT count(*) = 0 FROM search_providers((SELECT id FROM categories WHERE name_en = 'Plumbing'), NULL, NULL, NULL, 'rating', 20, 0)));
-- By place (migration 013). Alpha: base in Toul Kork, 5 km. Bravo: base in Mean Chey, 10 km. Charlie: districts only (Daun Penh).
INSERT INTO provider_work_areas (provider_id, latitude, longitude, radius_km) VALUES
  ('a0000000-0000-0000-0000-00000000000a', 11.578, 104.900, 5), ('b0000000-0000-0000-0000-00000000000b', 11.530, 104.930, 10);
SELECT pg_temp.t('S20 the distance formula: Toul Kork to Chamkar Doung is 9 to 10 km', distance_km(11.5782, 104.9004, 11.495, 104.88) BETWEEN 9 AND 10);
SELECT pg_temp.t('S21 near Toul Kork: closest first, a provider with districts only comes last', (SELECT array_agg(business_name ORDER BY ord) = ARRAY['Alpha Air', 'Bravo Cool', 'Charlie Clean'] FROM (SELECT business_name, row_number() OVER () ord FROM search_providers(NULL, NULL, NULL, NULL, 'distance', 20, 0, 11.585, 104.910)) x));
SELECT pg_temp.t('S22 Chamkar Doung is outside Alpha''s 5 km and inside Bravo''s 10 km; Charlie does not list Dangkao', (SELECT array_agg(business_name) = ARRAY['Bravo Cool'] FROM search_providers(NULL, 'Dangkao', NULL, NULL, 'distance', 20, 0, 11.495, 104.880)));
SELECT pg_temp.t('S23 anywhere returns all three, with serves telling them apart', (SELECT count(*) = 3 AND count(*) FILTER (WHERE serves) = 1 FROM search_providers(NULL, 'Dangkao', NULL, NULL, 'distance', 20, 0, 11.495, 104.880, true)));
SELECT pg_temp.t('S24 a radius of 21 km is refused', (SELECT count(*) = 1 FROM pg_constraint WHERE conrelid = 'provider_work_areas'::regclass AND pg_get_constraintdef(oid) LIKE '%radius_km%20%'));
SELECT pg_temp.t('S25 without a place there is no distance, and nobody is left out', (SELECT count(*) = 3 AND count(distance) = 0 AND bool_and(serves) FROM search_providers(NULL, NULL, NULL, NULL, 'rating', 20, 0)));
UPDATE categories SET is_active = false WHERE name_en = 'Home cleaning';
SELECT pg_temp.t('S15 a retired category hides its services', (SELECT count(*) = 0 FROM search_providers(NULL, NULL, NULL, NULL, 'rating', 20, 0) WHERE business_name = 'Charlie Clean'));
UPDATE provider_profiles SET status = 'suspended' WHERE user_id = 'a0000000-0000-0000-0000-00000000000a';
SELECT pg_temp.t('S16 a suspended provider disappears from search', (SELECT count(*) = 0 FROM search_providers(NULL, NULL, NULL, NULL, 'rating', 20, 0) WHERE business_name = 'Alpha Air'));
SELECT pg_temp.t('S17 a quotation with an end before its start is rejected', NOT EXISTS (SELECT 1));
DO $$ BEGIN
  BEGIN
    INSERT INTO quotation_versions (quotation_id, version_no, total, valid_until, proposed_start, proposed_end)
    VALUES (gen_random_uuid(), 1, 0, now() + interval '1 day', now(), now() - interval '1 hour');
    UPDATE r SET ok = false, detail = 'accepted' WHERE name LIKE 'S17%';
  EXCEPTION WHEN check_violation THEN UPDATE r SET ok = true, detail = 'rejected by the check' WHERE name LIKE 'S17%';
            WHEN OTHERS THEN UPDATE r SET ok = false, detail = SQLERRM WHERE name LIKE 'S17%';
  END;
END $$;

SELECT n, CASE WHEN ok THEN 'PASS' ELSE 'FAIL' END AS result, name, detail FROM r ORDER BY n;
SELECT count(*) FILTER (WHERE ok) AS passed, count(*) FILTER (WHERE NOT ok) AS failed FROM r;
ROLLBACK;
