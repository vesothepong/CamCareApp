-- Tests for migration 004 (customer profiles). Run after the schema and migrations 002, 003 and 004, on an empty copy.
BEGIN;
CREATE TEMP TABLE r (n serial, name text, ok boolean, detail text);
CREATE FUNCTION pg_temp.t(p_name text, p_ok boolean, p_detail text DEFAULT '') RETURNS void LANGUAGE sql AS
  $$ INSERT INTO r (name, ok, detail) VALUES (p_name, coalesce(p_ok, false), p_detail) $$;

-- A customer signs up the way the API does it: a users row, then the customer role.
INSERT INTO users (id, phone, display_name) VALUES ('11111111-0000-0000-0000-000000000001', '+85512000001', 'Dara');
INSERT INTO user_roles (user_id, role) VALUES ('11111111-0000-0000-0000-000000000001', 'customer');
SELECT pg_temp.t('P01 the customer role creates a customer profile',
  EXISTS (SELECT 1 FROM customer_profiles WHERE user_id = '11111111-0000-0000-0000-000000000001'));

-- An admin gets no customer profile.
INSERT INTO users (id, email, password_hash, display_name) VALUES ('22222222-0000-0000-0000-000000000002', 'a@x.test', 'h', 'Admin');
INSERT INTO user_roles (user_id, role) VALUES ('22222222-0000-0000-0000-000000000002', 'admin');
SELECT pg_temp.t('P02 an admin gets no customer profile',
  NOT EXISTS (SELECT 1 FROM customer_profiles WHERE user_id = '22222222-0000-0000-0000-000000000002'));

-- A provider signs up as a customer first, then applies: still exactly one profile.
INSERT INTO users (id, phone, display_name) VALUES ('33333333-0000-0000-0000-000000000003', '+85512000003', 'Sokha');
INSERT INTO user_roles (user_id, role) VALUES ('33333333-0000-0000-0000-000000000003', 'customer'), ('33333333-0000-0000-0000-000000000003', 'provider');
SELECT pg_temp.t('P03 a customer who becomes a provider keeps one profile',
  (SELECT count(*) FROM customer_profiles WHERE user_id = '33333333-0000-0000-0000-000000000003') = 1);

INSERT INTO provider_profiles (user_id, business_name, provider_type) VALUES ('33333333-0000-0000-0000-000000000003', 'Sokha Clean', 'individual');
UPDATE provider_profiles SET status = 'pending' WHERE user_id = '33333333-0000-0000-0000-000000000003';
UPDATE provider_profiles SET status = 'verified' WHERE user_id = '33333333-0000-0000-0000-000000000003';
INSERT INTO services (id, provider_id, category_id, title_en, booking_type, price_model, base_price, duration_minutes)
SELECT '44444444-0000-0000-0000-000000000004', '33333333-0000-0000-0000-000000000003', id, 'Standard clean', 'fixed_price', 'fixed', 25, 60
FROM categories WHERE name_en = 'Home cleaning';

-- The bug this migration fixes: a brand-new customer's first booking.
DO $$
BEGIN
  INSERT INTO bookings (customer_id, provider_id, service_id, address_line, address_district, booking_type, scheduled_start, scheduled_end)
  VALUES ('11111111-0000-0000-0000-000000000001', '33333333-0000-0000-0000-000000000003', '44444444-0000-0000-0000-000000000004',
          '[Street 1]', 'Daun Penh', 'fixed_price', now() + interval '1 day', now() + interval '1 day 1 hour');
  PERFORM pg_temp.t('P04 a new customer''s first booking is saved', true);
EXCEPTION WHEN OTHERS THEN
  PERFORM pg_temp.t('P04 a new customer''s first booking is saved', false, SQLERRM);
END $$;

-- Without the customer role there is still no profile, so the foreign key keeps protecting bookings.
INSERT INTO users (id, phone, display_name) VALUES ('55555555-0000-0000-0000-000000000005', '+85512000005', 'No role');
DO $$
BEGIN
  INSERT INTO bookings (customer_id, provider_id, service_id, address_line, address_district, booking_type)
  VALUES ('55555555-0000-0000-0000-000000000005', '33333333-0000-0000-0000-000000000003', '44444444-0000-0000-0000-000000000004',
          '[Street 1]', 'Daun Penh', 'fixed_price');
  PERFORM pg_temp.t('P05 a user without the customer role cannot book', false, 'insert succeeded');
EXCEPTION WHEN foreign_key_violation THEN
  PERFORM pg_temp.t('P05 a user without the customer role cannot book', true);
END $$;

SELECT n, CASE WHEN ok THEN 'PASS' ELSE 'FAIL' END AS result, name, detail FROM r ORDER BY n;
ROLLBACK;
