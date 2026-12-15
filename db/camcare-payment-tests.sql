-- Tests for migration 005 (KHQR payments). Run after the schema and migrations 002 to 005, on an empty copy.
BEGIN;
CREATE TEMP TABLE r (n serial, name text, ok boolean, detail text);
CREATE FUNCTION pg_temp.t(p_name text, p_ok boolean, p_detail text DEFAULT '') RETURNS void LANGUAGE sql AS
  $$ INSERT INTO r (name, ok, detail) VALUES (p_name, coalesce(p_ok, false), p_detail) $$;
-- Runs a statement and reports whether it failed.
CREATE FUNCTION pg_temp.fails(p_sql text) RETURNS boolean LANGUAGE plpgsql AS $$
BEGIN
  EXECUTE p_sql;
  RETURN false;
EXCEPTION WHEN OTHERS THEN
  RETURN true;
END $$;

-- A customer, a verified provider with a fixed-price service, and a booking.
INSERT INTO users (id, phone, display_name) VALUES ('11111111-0000-0000-0000-000000000001', '+85512000001', 'Dara'), ('33333333-0000-0000-0000-000000000003', '+85512000003', 'Sokha');
INSERT INTO user_roles (user_id, role) VALUES ('11111111-0000-0000-0000-000000000001', 'customer'), ('33333333-0000-0000-0000-000000000003', 'customer'), ('33333333-0000-0000-0000-000000000003', 'provider');
INSERT INTO provider_profiles (user_id, business_name, provider_type) VALUES ('33333333-0000-0000-0000-000000000003', 'Sokha Clean', 'individual');
UPDATE provider_profiles SET status = 'pending' WHERE user_id = '33333333-0000-0000-0000-000000000003';
UPDATE provider_profiles SET status = 'verified' WHERE user_id = '33333333-0000-0000-0000-000000000003';
INSERT INTO services (id, provider_id, category_id, title_en, booking_type, price_model, base_price, duration_minutes)
SELECT '44444444-0000-0000-0000-000000000004', '33333333-0000-0000-0000-000000000003', id, 'Standard clean', 'fixed_price', 'fixed', 25, 60
FROM categories WHERE name_en = 'Home cleaning';
INSERT INTO bookings (id, customer_id, provider_id, service_id, address_line, address_district, booking_type, scheduled_start, scheduled_end)
VALUES ('55555555-0000-0000-0000-000000000005', '11111111-0000-0000-0000-000000000001', '33333333-0000-0000-0000-000000000003', '44444444-0000-0000-0000-000000000004',
        'St 51', 'Daun Penh', 'fixed_price', now() + interval '1 day', now() + interval '1 day 1 hour');

SELECT pg_temp.t('K01 no payment before the booking waits for payment',
  pg_temp.fails($$INSERT INTO payments (booking_id, gateway, idempotency_key, method, amount, qr_payload, qr_md5, expires_at)
                  VALUES ('55555555-0000-0000-0000-000000000005', 'bakong', 'k0', 'khqr', 25, 'qr', repeat('a', 32), now() + interval '10 min')$$));

UPDATE bookings SET status = 'accepted' WHERE id = '55555555-0000-0000-0000-000000000005';
UPDATE bookings SET subtotal = 25, total = 25, commission_rate = 12, commission_amount = 3, status = 'payment_pending' WHERE id = '55555555-0000-0000-0000-000000000005';

SELECT pg_temp.t('K02 a KHQR payment needs its code, MD5 and expiry',
  pg_temp.fails($$INSERT INTO payments (booking_id, gateway, idempotency_key, method, amount)
                  VALUES ('55555555-0000-0000-0000-000000000005', 'bakong', 'k1', 'khqr', 25)$$));
SELECT pg_temp.t('K03 the amount must equal the booking total',
  pg_temp.fails($$INSERT INTO payments (booking_id, gateway, idempotency_key, method, amount, qr_payload, qr_md5, expires_at)
                  VALUES ('55555555-0000-0000-0000-000000000005', 'bakong', 'k2', 'khqr', 24, 'qr', repeat('b', 32), now() + interval '10 min')$$));
SELECT pg_temp.t('K04 the currency must equal the booking currency',
  pg_temp.fails($$INSERT INTO payments (booking_id, gateway, idempotency_key, method, amount, currency, qr_payload, qr_md5, expires_at)
                  VALUES ('55555555-0000-0000-0000-000000000005', 'bakong', 'k3', 'khqr', 25, 'KHR', 'qr', repeat('c', 32), now() + interval '10 min')$$));
SELECT pg_temp.t('K05 a payment cannot start as succeeded',
  pg_temp.fails($$INSERT INTO payments (booking_id, gateway, idempotency_key, method, amount, status, paid_at, qr_payload, qr_md5, expires_at)
                  VALUES ('55555555-0000-0000-0000-000000000005', 'bakong', 'k4', 'khqr', 25, 'succeeded', now(), 'qr', repeat('d', 32), now() + interval '10 min')$$));

INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, qr_payload, qr_md5, expires_at)
VALUES ('66666666-0000-0000-0000-000000000001', '55555555-0000-0000-0000-000000000005', 'bakong', 'khqr:1', 'khqr', 25, 'qr1', repeat('1', 32), now() + interval '10 min');
SELECT pg_temp.t('K06 a correct KHQR payment is stored', EXISTS (SELECT 1 FROM payments WHERE id = '66666666-0000-0000-0000-000000000001'));

SELECT pg_temp.t('K07 the same code cannot be stored twice',
  pg_temp.fails($$INSERT INTO payments (booking_id, gateway, idempotency_key, method, amount, qr_payload, qr_md5, expires_at)
                  VALUES ('55555555-0000-0000-0000-000000000005', 'bakong', 'khqr:dup', 'khqr', 25, 'qr1', repeat('1', 32), now() + interval '10 min')$$));
SELECT pg_temp.t('K08 the amount of a payment cannot change',
  pg_temp.fails($$UPDATE payments SET amount = 1 WHERE id = '66666666-0000-0000-0000-000000000001'$$));
SELECT pg_temp.t('K09 the code of a payment cannot change',
  pg_temp.fails($$UPDATE payments SET qr_payload = 'other' WHERE id = '66666666-0000-0000-0000-000000000001'$$));
SELECT pg_temp.t('K10 the booking cannot be paid while the payment is pending',
  pg_temp.fails($$UPDATE bookings SET status = 'paid' WHERE id = '55555555-0000-0000-0000-000000000005'$$));
SELECT pg_temp.t('K11 pending cannot jump to refunded',
  pg_temp.fails($$UPDATE payments SET status = 'refunded' WHERE id = '66666666-0000-0000-0000-000000000001'$$));

-- A second code for the same booking (the first one expired).
UPDATE payments SET status = 'failed' WHERE id = '66666666-0000-0000-0000-000000000001';
INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, qr_payload, qr_md5, expires_at)
VALUES ('66666666-0000-0000-0000-000000000002', '55555555-0000-0000-0000-000000000005', 'bakong', 'khqr:2', 'khqr', 25, 'qr2', repeat('2', 32), now() + interval '10 min');
SELECT pg_temp.t('K12 a failed payment cannot succeed later',
  pg_temp.fails($$UPDATE payments SET status = 'succeeded', paid_at = now(), gateway_ref = 'x' WHERE id = '66666666-0000-0000-0000-000000000001'$$));

UPDATE payments SET status = 'succeeded', paid_at = now(), gateway_ref = 'bakong-hash-1' WHERE id = '66666666-0000-0000-0000-000000000002';
UPDATE bookings SET status = 'paid' WHERE id = '55555555-0000-0000-0000-000000000005';
SELECT pg_temp.t('K13 the payment succeeds, then the booking is paid',
  (SELECT status FROM bookings WHERE id = '55555555-0000-0000-0000-000000000005') = 'paid');
SELECT pg_temp.t('K14 a succeeded payment keeps its reference',
  pg_temp.fails($$UPDATE payments SET gateway_ref = 'other' WHERE id = '66666666-0000-0000-0000-000000000002'$$));
SELECT pg_temp.t('K15 no new payment once the booking is paid',
  pg_temp.fails($$INSERT INTO payments (booking_id, gateway, idempotency_key, method, amount, qr_payload, qr_md5, expires_at)
                  VALUES ('55555555-0000-0000-0000-000000000005', 'bakong', 'khqr:3', 'khqr', 25, 'qr3', repeat('3', 32), now() + interval '10 min')$$));
SELECT pg_temp.t('K16 a succeeded payment can be refunded', NOT
  pg_temp.fails($$UPDATE payments SET status = 'refunded' WHERE id = '66666666-0000-0000-0000-000000000002'$$));

SELECT n, name, CASE WHEN ok THEN 'PASS' ELSE 'FAIL' END AS result, detail FROM r ORDER BY n;
SELECT count(*) FILTER (WHERE ok) AS passed, count(*) FILTER (WHERE NOT ok) AS failed FROM r;
ROLLBACK;
