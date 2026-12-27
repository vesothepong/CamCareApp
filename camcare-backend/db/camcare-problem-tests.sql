-- Tests for migration 024 (report a problem, marks, money outside CamCare). Run on a database with every migration. Everything is rolled back at the end.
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
INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, qr_payload, qr_md5, expires_at)
VALUES ('99999999-0000-0000-0000-000000000001', 'f5555555-0000-0000-0000-000000000005', 'bakong', 'p1', 'khqr', 15, 'qr', md5('p1'), now() + interval '10 min');
UPDATE payments SET status = 'succeeded', paid_at = now(), gateway_ref = 'x' WHERE id = '99999999-0000-0000-0000-000000000001';
UPDATE bookings SET status = 'paid' WHERE id = 'f5555555-0000-0000-0000-000000000005';
UPDATE bookings SET status = 'disputed' WHERE id = 'f5555555-0000-0000-0000-000000000005';

SELECT pg_temp.t('P01 a report by the provider needs a time to answer by', pg_temp.fails($$INSERT INTO disputes (booking_id, opened_by, reason, kind) VALUES ('f5555555-0000-0000-0000-000000000005', 'f3333333-0000-0000-0000-000000000003', 'It can not be repaired', 'cant_repair')$$));
SELECT pg_temp.t('P02 an unknown kind is refused', pg_temp.fails($$INSERT INTO disputes (booking_id, opened_by, reason, kind, answer_by) VALUES ('f5555555-0000-0000-0000-000000000005', 'f3333333-0000-0000-0000-000000000003', 'It can not be repaired', 'bored', now() + interval '24 hours')$$));
SELECT pg_temp.t('P03 a customer''s own report still works', NOT pg_temp.fails($$INSERT INTO disputes (id, booking_id, opened_by, reason) VALUES ('d0000000-0000-0000-0000-000000000001', 'f5555555-0000-0000-0000-000000000005', 'f1111111-0000-0000-0000-000000000001', 'Nobody came to my house')$$));
SELECT pg_temp.t('P04 one open problem per job', pg_temp.fails($$INSERT INTO disputes (booking_id, opened_by, reason, kind, answer_by) VALUES ('f5555555-0000-0000-0000-000000000005', 'f3333333-0000-0000-0000-000000000003', 'It can not be repaired', 'cant_repair', now() + interval '24 hours')$$));
SELECT pg_temp.t('P05 a customer''s report has no fault', pg_temp.fails($$UPDATE disputes SET status = 'resolved', decision = 'refund', refund_amount = 15, decided_by = 'f3333333-0000-0000-0000-000000000003', decided_at = now(), fault = 'provider' WHERE id = 'd0000000-0000-0000-0000-000000000001'$$));
UPDATE disputes SET status = 'resolved', decision = 'refund', refund_amount = 15, decided_by = 'f3333333-0000-0000-0000-000000000003', decided_at = now() WHERE id = 'd0000000-0000-0000-0000-000000000001';
SELECT pg_temp.t('P06 the provider''s report is saved', NOT pg_temp.fails($$INSERT INTO disputes (id, booking_id, opened_by, reason, kind, answer_by) VALUES ('d0000000-0000-0000-0000-000000000002', 'f5555555-0000-0000-0000-000000000005', 'f3333333-0000-0000-0000-000000000003', 'It can not be repaired', 'cant_repair', now() + interval '24 hours')$$));
SELECT pg_temp.t('P07 an answer has a time', pg_temp.fails($$UPDATE disputes SET customer_agreed = true WHERE id = 'd0000000-0000-0000-0000-000000000002'$$));
SELECT pg_temp.t('P08 no needs the customer''s words', pg_temp.fails($$UPDATE disputes SET customer_agreed = false, customer_responded_at = now() WHERE id = 'd0000000-0000-0000-0000-000000000002'$$));
SELECT pg_temp.t('P09 no with the customer''s words is saved', NOT pg_temp.fails($$UPDATE disputes SET customer_agreed = false, customer_response = 'He never opened it', customer_responded_at = now() WHERE id = 'd0000000-0000-0000-0000-000000000002'$$));
SELECT pg_temp.t('P10 a photo can be added', NOT pg_temp.fails($$INSERT INTO attachments (id, uploader_id, file_key, mime_type, size_bytes) VALUES ('a0000000-0000-0000-0000-000000000001', 'f3333333-0000-0000-0000-000000000003', 'problems/x/y.jpg', 'image/jpeg', 10);
  INSERT INTO dispute_evidence (dispute_id, attachment_id) VALUES ('d0000000-0000-0000-0000-000000000002', 'a0000000-0000-0000-0000-000000000001')$$));
SELECT pg_temp.t('P11 a decision says whose fault it is', pg_temp.fails($$UPDATE disputes SET status = 'resolved', decision = 'refund', refund_amount = 15, decided_by = 'f3333333-0000-0000-0000-000000000003', decided_at = now() WHERE id = 'd0000000-0000-0000-0000-000000000002'$$)
  AND NOT pg_temp.fails($$UPDATE disputes SET status = 'resolved', decision = 'refund', refund_amount = 15, decided_by = 'f3333333-0000-0000-0000-000000000003', decided_at = now(), fault = 'provider' WHERE id = 'd0000000-0000-0000-0000-000000000002'$$));
SELECT pg_temp.t('P12 a settled problem ends the job like a cancellation', NOT pg_temp.fails($$UPDATE bookings SET status = 'cancelled', cancel_reason = 'The provider did not do the job.' WHERE id = 'f5555555-0000-0000-0000-000000000005'$$));
SELECT pg_temp.t('P13 one mark per job', NOT pg_temp.fails($$INSERT INTO provider_marks (provider_id, booking_id, dispute_id, reason, created_by) VALUES ('f3333333-0000-0000-0000-000000000003', 'f5555555-0000-0000-0000-000000000005', 'd0000000-0000-0000-0000-000000000002', 'decided', 'f3333333-0000-0000-0000-000000000003')$$)
  AND pg_temp.fails($$INSERT INTO provider_marks (provider_id, booking_id, reason, created_by) VALUES ('f3333333-0000-0000-0000-000000000003', 'f5555555-0000-0000-0000-000000000005', 'cant_do', 'f3333333-0000-0000-0000-000000000003')$$));
SELECT pg_temp.t('P14 money outside CamCare: yes needs an amount, no has none', pg_temp.fails($$INSERT INTO outside_payments (booking_id, paid) VALUES ('f5555555-0000-0000-0000-000000000005', true)$$)
  AND pg_temp.fails($$INSERT INTO outside_payments (booking_id, paid, amount) VALUES ('f5555555-0000-0000-0000-000000000005', false, 5)$$)
  AND NOT pg_temp.fails($$INSERT INTO outside_payments (booking_id, paid, amount, note) VALUES ('f5555555-0000-0000-0000-000000000005', true, 5, 'Cash')$$));
SELECT pg_temp.t('P15 and it is answered once', pg_temp.fails($$INSERT INTO outside_payments (booking_id, paid) VALUES ('f5555555-0000-0000-0000-000000000005', false)$$));
SELECT CASE WHEN ok THEN 'PASS' ELSE 'FAIL' END AS result, name FROM r ORDER BY n;
SELECT count(*) FILTER (WHERE ok) AS passed, count(*) FILTER (WHERE NOT ok) AS failed FROM r;
ROLLBACK;
