-- Tests for migration 010 (trust: provider photos, review moderation, reports). Run after the schema and migrations 002 to 010,
-- on an empty copy:  psql -v ON_ERROR_STOP=1 -f camcare-trust-tests.sql <database>
-- Everything runs inside one transaction that is rolled back at the end, so no data is kept.
BEGIN;

CREATE TEMP TABLE test_results (n serial, name text, ok boolean, detail text);

CREATE FUNCTION pg_temp.expect_ok(p_name text, p_body text) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
  BEGIN
    EXECUTE 'DO $t$ BEGIN ' || p_body || ' END $t$';
    INSERT INTO test_results (name, ok, detail) VALUES (p_name, true, 'accepted as expected');
  EXCEPTION WHEN OTHERS THEN
    INSERT INTO test_results (name, ok, detail) VALUES (p_name, false, 'unexpected error: ' || SQLERRM);
  END;
END $$;

CREATE FUNCTION pg_temp.expect_error(p_name text, p_body text) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
  BEGIN
    EXECUTE 'DO $t$ BEGIN ' || p_body || ' END $t$';
    INSERT INTO test_results (name, ok, detail) VALUES (p_name, false, 'the statement was accepted but must be rejected');
  EXCEPTION WHEN OTHERS THEN
    INSERT INTO test_results (name, ok, detail) VALUES (p_name, true, 'rejected: ' || SQLERRM);
  END;
END $$;

CREATE FUNCTION pg_temp.expect_true(p_name text, p_query text) RETURNS void LANGUAGE plpgsql AS $$
DECLARE v boolean;
BEGIN
  EXECUTE p_query INTO v;
  INSERT INTO test_results (name, ok, detail) VALUES (p_name, coalesce(v, false), CASE WHEN v THEN 'condition holds' ELSE 'condition is false' END);
END $$;

-- ---------- Setup: a customer, a verified provider, a finished booking with a review ----------
-- The booking's long road to "completed" is tested elsewhere; here it is inserted directly with the triggers paused.
SET LOCAL session_replication_role = replica;
INSERT INTO users (id, phone, display_name) VALUES
  ('a1000000-0000-4000-8000-000000000001', '+85512900001', 'Srey Pov'),
  ('a1000000-0000-4000-8000-000000000002', '+85512900002', 'Dara Chan'),
  ('a1000000-0000-4000-8000-000000000003', '+85512900003', 'Admin');
INSERT INTO customer_profiles (user_id) VALUES ('a1000000-0000-4000-8000-000000000001');
INSERT INTO provider_profiles (user_id, business_name, provider_type, status) VALUES
  ('a1000000-0000-4000-8000-000000000002', 'Dara Cool Air', 'individual', 'verified');
INSERT INTO services (id, provider_id, category_id, title_en, booking_type, price_model, base_price, duration_minutes)
SELECT 'a2000000-0000-4000-8000-000000000001', 'a1000000-0000-4000-8000-000000000002', id, 'AC clean', 'fixed_price', 'fixed', 25, 60
FROM categories ORDER BY sort_order LIMIT 1;
INSERT INTO bookings (id, customer_id, provider_id, service_id, address_line, address_district, booking_type, status, scheduled_start, scheduled_end)
VALUES ('a3000000-0000-4000-8000-000000000001', 'a1000000-0000-4000-8000-000000000001', 'a1000000-0000-4000-8000-000000000002',
        'a2000000-0000-4000-8000-000000000001', '[Street 1]', 'Daun Penh', 'fixed_price', 'completed', now() - interval '2 days', now() - interval '2 days' + interval '1 hour');
INSERT INTO reviews (id, booking_id, customer_id, provider_id, rating, comment) VALUES
  ('a4000000-0000-4000-8000-000000000001', 'a3000000-0000-4000-8000-000000000001', 'a1000000-0000-4000-8000-000000000001',
   'a1000000-0000-4000-8000-000000000002', 1, 'Terrible');
SET LOCAL session_replication_role = origin;
UPDATE reviews SET rating = 1 WHERE id = 'a4000000-0000-4000-8000-000000000001'; -- runs the rating trigger once

-- ---------- Photos ----------
SELECT pg_temp.expect_ok('R01 a provider can add a profile photo',
  $b$INSERT INTO provider_photos (provider_id, kind, file_key, mime_type, size_bytes)
     VALUES ('a1000000-0000-4000-8000-000000000002', 'profile', 'provider-photos/p/1.jpg', 'image/jpeg', 1000);$b$);
SELECT pg_temp.expect_error('R02 a second profile photo is refused (one per provider)',
  $b$INSERT INTO provider_photos (provider_id, kind, file_key, mime_type, size_bytes)
     VALUES ('a1000000-0000-4000-8000-000000000002', 'profile', 'provider-photos/p/2.jpg', 'image/jpeg', 1000);$b$);
SELECT pg_temp.expect_true('R03 the upsert replaces the profile photo and returns the old key',
  $b$WITH old AS (SELECT file_key FROM provider_photos WHERE provider_id = 'a1000000-0000-4000-8000-000000000002' AND kind = 'profile'),
     up AS (INSERT INTO provider_photos (id, provider_id, kind, file_key, mime_type, size_bytes, caption, created_at)
            VALUES (gen_random_uuid(), 'a1000000-0000-4000-8000-000000000002', 'profile', 'provider-photos/p/3.jpg', 'image/png', 900, NULL, now())
            ON CONFLICT (provider_id) WHERE kind = 'profile'
            DO UPDATE SET id = EXCLUDED.id, file_key = EXCLUDED.file_key, mime_type = EXCLUDED.mime_type, size_bytes = EXCLUDED.size_bytes,
                          caption = NULL, created_at = EXCLUDED.created_at RETURNING id)
     SELECT (SELECT file_key FROM old) = 'provider-photos/p/1.jpg'
        AND (SELECT count(*) FROM up) = 1$b$);
SELECT pg_temp.expect_true('R04 after replacing, there is still one profile photo, the new one',
  $b$SELECT count(*) = 1 AND min(file_key) = 'provider-photos/p/3.jpg' FROM provider_photos WHERE kind = 'profile'$b$);
SELECT pg_temp.expect_ok('R05 eight work photos are accepted',
  $b$INSERT INTO provider_photos (provider_id, kind, file_key, mime_type, size_bytes)
     SELECT 'a1000000-0000-4000-8000-000000000002', 'work', 'provider-photos/p/w' || g || '.jpg', 'image/jpeg', 1000 FROM generate_series(1, 8) g;$b$);
SELECT pg_temp.expect_error('R06 a ninth work photo is refused',
  $b$INSERT INTO provider_photos (provider_id, kind, file_key, mime_type, size_bytes)
     VALUES ('a1000000-0000-4000-8000-000000000002', 'work', 'provider-photos/p/w9.jpg', 'image/jpeg', 1000);$b$);
SELECT pg_temp.expect_error('R07 a GIF or a file over 5 MB is refused',
  $b$INSERT INTO provider_photos (provider_id, kind, file_key, mime_type, size_bytes)
     VALUES ('a1000000-0000-4000-8000-000000000002', 'work', 'provider-photos/p/x.gif', 'image/gif', 6000000);$b$);

-- ---------- Review moderation ----------
SELECT pg_temp.expect_true('R08 before hiding, the 1-star review counts in the rating',
  $b$SELECT rating_count = 1 AND rating_avg = 1 FROM provider_profiles WHERE user_id = 'a1000000-0000-4000-8000-000000000002'$b$);
SELECT pg_temp.expect_error('R09 hiding a review without a reason is refused',
  $b$UPDATE reviews SET is_hidden = true WHERE id = 'a4000000-0000-4000-8000-000000000001';$b$);
SELECT pg_temp.expect_ok('R10 hiding with a reason works',
  $b$UPDATE reviews SET is_hidden = true, hidden_reason = 'Insults', hidden_by = 'a1000000-0000-4000-8000-000000000003', hidden_at = now()
     WHERE id = 'a4000000-0000-4000-8000-000000000001';$b$);
SELECT pg_temp.expect_true('R11 a hidden review leaves the rating',
  $b$SELECT rating_count = 0 AND rating_avg = 0 FROM provider_profiles WHERE user_id = 'a1000000-0000-4000-8000-000000000002'$b$);
SELECT pg_temp.expect_error('R12 a visible review cannot keep a hidden reason',
  $b$UPDATE reviews SET is_hidden = false WHERE id = 'a4000000-0000-4000-8000-000000000001';$b$);
SELECT pg_temp.expect_ok('R13 showing it again clears the reason, and it counts again',
  $b$UPDATE reviews SET is_hidden = false, hidden_reason = NULL, hidden_by = NULL, hidden_at = NULL WHERE id = 'a4000000-0000-4000-8000-000000000001';
     IF (SELECT rating_count FROM provider_profiles WHERE user_id = 'a1000000-0000-4000-8000-000000000002') <> 1 THEN RAISE EXCEPTION 'not counted'; END IF;$b$);
SELECT pg_temp.expect_error('R14 the application cannot delete a review',
  $b$SET LOCAL ROLE camcare_app; DELETE FROM reviews;$b$);

-- ---------- Reports ----------
SELECT pg_temp.expect_ok('R15 the customer reports the provider',
  $b$INSERT INTO reports (reporter_id, reported_user_id, booking_id, reason, details)
     VALUES ('a1000000-0000-4000-8000-000000000001', 'a1000000-0000-4000-8000-000000000002', 'a3000000-0000-4000-8000-000000000001', 'pay_outside', 'Asked for cash');$b$);
SELECT pg_temp.expect_error('R16 a second open report on the same booking by the same person is refused',
  $b$INSERT INTO reports (reporter_id, reported_user_id, booking_id, reason)
     VALUES ('a1000000-0000-4000-8000-000000000001', 'a1000000-0000-4000-8000-000000000002', 'a3000000-0000-4000-8000-000000000001', 'rude');$b$);
SELECT pg_temp.expect_ok('R17 the provider reports the review on the same booking (a different report)',
  $b$INSERT INTO reports (reporter_id, reported_user_id, booking_id, review_id, reason)
     VALUES ('a1000000-0000-4000-8000-000000000002', 'a1000000-0000-4000-8000-000000000001', 'a3000000-0000-4000-8000-000000000001',
             'a4000000-0000-4000-8000-000000000001', 'fake_review');$b$);
SELECT pg_temp.expect_ok('R18 the provider can also report the customer on that booking (no review attached)',
  $b$INSERT INTO reports (reporter_id, reported_user_id, booking_id, reason)
     VALUES ('a1000000-0000-4000-8000-000000000002', 'a1000000-0000-4000-8000-000000000001', 'a3000000-0000-4000-8000-000000000001', 'rude');$b$);
SELECT pg_temp.expect_error('R19 nobody can report themselves',
  $b$INSERT INTO reports (reporter_id, reported_user_id, booking_id, reason)
     VALUES ('a1000000-0000-4000-8000-000000000003', 'a1000000-0000-4000-8000-000000000003', 'a3000000-0000-4000-8000-000000000001', 'rude');$b$);
SELECT pg_temp.expect_error('R20 "other" needs details',
  $b$INSERT INTO reports (reporter_id, reported_user_id, booking_id, reason)
     VALUES ('a1000000-0000-4000-8000-000000000003', 'a1000000-0000-4000-8000-000000000002', 'a3000000-0000-4000-8000-000000000001', 'other');$b$);
SELECT pg_temp.expect_error('R21 "fake review" needs a review',
  $b$INSERT INTO reports (reporter_id, reported_user_id, booking_id, reason)
     VALUES ('a1000000-0000-4000-8000-000000000003', 'a1000000-0000-4000-8000-000000000002', 'a3000000-0000-4000-8000-000000000001', 'fake_review');$b$);
SELECT pg_temp.expect_error('R22 a report about a review cannot use a booking reason such as "no show"',
  $b$INSERT INTO reports (reporter_id, reported_user_id, booking_id, review_id, reason)
     VALUES ('a1000000-0000-4000-8000-000000000003', 'a1000000-0000-4000-8000-000000000001', 'a3000000-0000-4000-8000-000000000001',
             'a4000000-0000-4000-8000-000000000001', 'no_show');$b$);
SELECT pg_temp.expect_error('R23 closing a report without a note or an admin is refused',
  $b$UPDATE reports SET status = 'closed', outcome = 'warned' WHERE reason = 'pay_outside';$b$);
SELECT pg_temp.expect_error('R24 "review hidden" is refused on a report without a review',
  $b$UPDATE reports SET status = 'closed', outcome = 'review_hidden', decision_note = 'x', decided_by = 'a1000000-0000-4000-8000-000000000003', decided_at = now()
     WHERE reason = 'pay_outside';$b$);
SELECT pg_temp.expect_ok('R25 closing with an outcome, a note and the admin works',
  $b$UPDATE reports SET status = 'closed', outcome = 'warned', decision_note = 'First warning', decided_by = 'a1000000-0000-4000-8000-000000000003', decided_at = now()
     WHERE reason = 'pay_outside';$b$);
SELECT pg_temp.expect_ok('R26 once closed, the same person can report the same booking again',
  $b$INSERT INTO reports (reporter_id, reported_user_id, booking_id, reason)
     VALUES ('a1000000-0000-4000-8000-000000000001', 'a1000000-0000-4000-8000-000000000002', 'a3000000-0000-4000-8000-000000000001', 'late');$b$);
SELECT pg_temp.expect_error('R27 the application cannot delete a report',
  $b$SET LOCAL ROLE camcare_app; DELETE FROM reports;$b$);
SELECT pg_temp.expect_ok('R28 the application can read and close reports and manage photos',
  $b$SET LOCAL ROLE camcare_app;
     PERFORM count(*) FROM reports;
     UPDATE reports SET status = 'closed', outcome = 'no_action', decision_note = 'ok', decided_by = 'a1000000-0000-4000-8000-000000000003', decided_at = now()
       WHERE reason = 'late';
     DELETE FROM provider_photos WHERE file_key = 'provider-photos/p/w8.jpg';
     RESET ROLE;$b$);

SELECT n, CASE WHEN ok THEN 'PASS' ELSE 'FAIL' END AS result, name, detail FROM test_results ORDER BY n;
SELECT count(*) FILTER (WHERE ok) AS passed, count(*) FILTER (WHERE NOT ok) AS failed FROM test_results;
ROLLBACK;
