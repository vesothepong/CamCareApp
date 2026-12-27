-- Tests for migration 023 (extra work). Run on a database with every migration. Everything is rolled back at the end.
BEGIN;
CREATE TEMP TABLE r (n serial, name text, ok boolean);
CREATE FUNCTION pg_temp.t(p_name text, p_ok boolean) RETURNS void LANGUAGE sql AS $$ INSERT INTO r (name, ok) VALUES (p_name, coalesce(p_ok, false)) $$;
CREATE FUNCTION pg_temp.fails(p_sql text) RETURNS boolean LANGUAGE plpgsql AS $$
BEGIN
  EXECUTE p_sql;
  RETURN false;
EXCEPTION WHEN OTHERS THEN
  RETURN true;
END $$;
CREATE FUNCTION pg_temp.pay(p_key text, p_amount numeric, p_extra text) RETURNS text LANGUAGE sql AS $$
  SELECT format('INSERT INTO payments (id, booking_id, extra_work_id, gateway, idempotency_key, method, amount, qr_payload, qr_md5, expires_at) VALUES (%L, %L, %s, ''bakong'', %L, ''khqr'', %s, ''qr'', %L, now() + interval ''10 min'')',
    '99999999-0000-0000-0000-00000000000' || right(p_key, 1), 'f5555555-0000-0000-0000-000000000005', coalesce(quote_literal(p_extra), 'NULL'), p_key, p_amount, md5(p_key)) $$;

INSERT INTO users (id, phone, display_name) VALUES ('f1111111-0000-0000-0000-000000000001', '+85599900001', 'Dara'), ('f3333333-0000-0000-0000-000000000003', '+85599900003', 'Sokha');
INSERT INTO user_roles (user_id, role) VALUES ('f1111111-0000-0000-0000-000000000001', 'customer'), ('f3333333-0000-0000-0000-000000000003', 'customer'), ('f3333333-0000-0000-0000-000000000003', 'provider');
INSERT INTO provider_profiles (user_id, business_name, provider_type) VALUES ('f3333333-0000-0000-0000-000000000003', 'Extra Test', 'individual');
UPDATE provider_profiles SET status = 'pending' WHERE user_id = 'f3333333-0000-0000-0000-000000000003';
UPDATE provider_profiles SET status = 'verified' WHERE user_id = 'f3333333-0000-0000-0000-000000000003';
INSERT INTO services (id, provider_id, category_id, title_en, booking_type, price_model, base_price, duration_minutes)
SELECT 'f4444444-0000-0000-0000-000000000004', 'f3333333-0000-0000-0000-000000000003', id, 'Clean', 'fixed_price', 'fixed', 15, 60 FROM categories WHERE name_en = 'Home cleaning';
INSERT INTO bookings (id, customer_id, provider_id, service_id, address_line, address_district, booking_type, scheduled_start, scheduled_end)
VALUES ('f5555555-0000-0000-0000-000000000005', 'f1111111-0000-0000-0000-000000000001', 'f3333333-0000-0000-0000-000000000003', 'f4444444-0000-0000-0000-000000000004',
        'St 51', 'Daun Penh', 'fixed_price', now() + interval '400 day', now() + interval '400 day 1 hour');
UPDATE bookings SET status = 'accepted' WHERE id = 'f5555555-0000-0000-0000-000000000005';
UPDATE bookings SET status = 'payment_pending', subtotal = 15, total = 15, commission_rate = 12, commission_amount = 1.80 WHERE id = 'f5555555-0000-0000-0000-000000000005';
SELECT pg_temp.t('X01 the job itself is paid as before', NOT pg_temp.fails(pg_temp.pay('x1', 15, NULL)));
UPDATE payments SET status = 'succeeded', paid_at = now(), gateway_ref = 'x' WHERE id = '99999999-0000-0000-0000-000000000001';
UPDATE bookings SET status = 'paid' WHERE id = 'f5555555-0000-0000-0000-000000000005';

INSERT INTO extra_works (id, booking_id, description, labor_amount, parts_amount) VALUES ('f6666666-0000-0000-0000-000000000006', 'f5555555-0000-0000-0000-000000000005', 'New fan motor', 3, 5);
SELECT pg_temp.t('X02 one open question per job', pg_temp.fails($$INSERT INTO extra_works (booking_id, description, labor_amount, parts_amount) VALUES ('f5555555-0000-0000-0000-000000000005', 'Another thing', 3, 0)$$));
SELECT pg_temp.t('X03 an extra needs a price', pg_temp.fails($$INSERT INTO extra_works (booking_id, description, labor_amount, parts_amount, status, closed_at) VALUES ('f5555555-0000-0000-0000-000000000005', 'For free', 0, 0, 'declined', now())$$));
SELECT pg_temp.t('X04 no payment for it before the job is being done', pg_temp.fails(pg_temp.pay('x2', 8, 'f6666666-0000-0000-0000-000000000006')));
UPDATE bookings SET status = 'in_progress' WHERE id = 'f5555555-0000-0000-0000-000000000005';
SELECT pg_temp.t('X05 the payment must be its exact price', pg_temp.fails(pg_temp.pay('x2', 9, 'f6666666-0000-0000-0000-000000000006')));
SELECT pg_temp.t('X06 the job is not paid twice', pg_temp.fails(pg_temp.pay('x2', 15, NULL)));
SELECT pg_temp.t('X07 not marked paid without a payment', pg_temp.fails($$UPDATE extra_works SET status = 'paid', commission_amount = 0.36, closed_at = now() WHERE id = 'f6666666-0000-0000-0000-000000000006'$$));
SELECT pg_temp.t('X08 its own payment works, next to the paid job', NOT pg_temp.fails(pg_temp.pay('x3', 8, 'f6666666-0000-0000-0000-000000000006')));
SELECT pg_temp.t('X09 and succeeds', NOT pg_temp.fails($$UPDATE payments SET status = 'succeeded', paid_at = now(), gateway_ref = 'y' WHERE id = '99999999-0000-0000-0000-000000000003'$$));
SELECT pg_temp.t('X10 the price cannot change', pg_temp.fails($$UPDATE extra_works SET labor_amount = 30 WHERE id = 'f6666666-0000-0000-0000-000000000006'$$));
SELECT pg_temp.t('X11 then it is paid, and the booking total follows', NOT pg_temp.fails($$UPDATE extra_works SET status = 'paid', commission_amount = 0.36, closed_at = now() WHERE id = 'f6666666-0000-0000-0000-000000000006';
  UPDATE bookings SET total = 23, subtotal = 23, commission_amount = 2.16 WHERE id = 'f5555555-0000-0000-0000-000000000005'$$));
SELECT pg_temp.t('X12 an answer is final', pg_temp.fails($$UPDATE extra_works SET status = 'declined', commission_amount = NULL WHERE id = 'f6666666-0000-0000-0000-000000000006'$$));
INSERT INTO conversations (id, customer_id, provider_id) VALUES ('f7777777-0000-0000-0000-000000000007', 'f1111111-0000-0000-0000-000000000001', 'f3333333-0000-0000-0000-000000000003');
SELECT pg_temp.t('X13 only the provider posts its card', pg_temp.fails($$INSERT INTO messages (conversation_id, sender_id, kind, body, extra_work_id) VALUES ('f7777777-0000-0000-0000-000000000007', 'f1111111-0000-0000-0000-000000000001', 'system', 'Extra', 'f6666666-0000-0000-0000-000000000006')$$)
  AND NOT pg_temp.fails($$INSERT INTO messages (conversation_id, sender_id, kind, body, extra_work_id) VALUES ('f7777777-0000-0000-0000-000000000007', 'f3333333-0000-0000-0000-000000000003', 'system', 'Extra', 'f6666666-0000-0000-0000-000000000006')$$));
SELECT CASE WHEN ok THEN 'PASS' ELSE 'FAIL' END AS result, name FROM r ORDER BY n;
SELECT count(*) FILTER (WHERE ok) AS passed, count(*) FILTER (WHERE NOT ok) AS failed FROM r;
ROLLBACK;
