-- Tests for migration 006 (quotation cards in the chat). Run after the schema and migrations 002 to 006, on an empty copy.
BEGIN;
CREATE TEMP TABLE r (n serial, name text, ok boolean, detail text);
CREATE FUNCTION pg_temp.t(p_name text, p_ok boolean, p_detail text DEFAULT '') RETURNS void LANGUAGE sql AS
  $$ INSERT INTO r (name, ok, detail) VALUES (p_name, coalesce(p_ok, false), p_detail) $$;
CREATE FUNCTION pg_temp.fails(p_sql text) RETURNS boolean LANGUAGE plpgsql AS $$
BEGIN
  EXECUTE p_sql;
  RETURN false;
EXCEPTION WHEN OTHERS THEN
  RETURN true;
END $$;

-- A customer, a verified provider with a quote-based service, two bookings with a chat each, and a quotation on the first.
INSERT INTO users (id, phone, display_name) VALUES ('11111111-0000-0000-0000-000000000001', '+85512000001', 'Dara'), ('33333333-0000-0000-0000-000000000003', '+85512000003', 'Sokha');
INSERT INTO user_roles (user_id, role) VALUES ('11111111-0000-0000-0000-000000000001', 'customer'), ('33333333-0000-0000-0000-000000000003', 'customer'), ('33333333-0000-0000-0000-000000000003', 'provider');
INSERT INTO provider_profiles (user_id, business_name, provider_type) VALUES ('33333333-0000-0000-0000-000000000003', 'Sokha Cool Air', 'individual');
UPDATE provider_profiles SET status = 'pending' WHERE user_id = '33333333-0000-0000-0000-000000000003';
UPDATE provider_profiles SET status = 'verified' WHERE user_id = '33333333-0000-0000-0000-000000000003';
INSERT INTO services (id, provider_id, category_id, title_en, booking_type, price_model, duration_minutes)
SELECT '44444444-0000-0000-0000-000000000004', '33333333-0000-0000-0000-000000000003', id, 'AC repair', 'quote_based', 'quote', 60
FROM categories WHERE name_en = 'AC repair and service';
INSERT INTO bookings (id, customer_id, provider_id, service_id, address_line, address_district, booking_type)
VALUES ('55555555-0000-0000-0000-000000000005', '11111111-0000-0000-0000-000000000001', '33333333-0000-0000-0000-000000000003', '44444444-0000-0000-0000-000000000004', 'St 51', 'Daun Penh', 'quote_based'),
       ('55555555-0000-0000-0000-000000000006', '11111111-0000-0000-0000-000000000001', '33333333-0000-0000-0000-000000000003', '44444444-0000-0000-0000-000000000004', 'St 63', 'Chamkarmon', 'quote_based');
INSERT INTO conversations (id, booking_id, customer_id, provider_id) VALUES
  ('77777777-0000-0000-0000-000000000001', '55555555-0000-0000-0000-000000000005', '11111111-0000-0000-0000-000000000001', '33333333-0000-0000-0000-000000000003'),
  ('77777777-0000-0000-0000-000000000002', '55555555-0000-0000-0000-000000000006', '11111111-0000-0000-0000-000000000001', '33333333-0000-0000-0000-000000000003');
INSERT INTO quotations (id, booking_id) VALUES ('88888888-0000-0000-0000-000000000001', '55555555-0000-0000-0000-000000000005');
INSERT INTO quotation_versions (id, quotation_id, version_no, total, valid_until)
VALUES ('99999999-0000-0000-0000-000000000001', '88888888-0000-0000-0000-000000000001', 1, 85, now() + interval '5 days');

INSERT INTO messages (conversation_id, sender_id, kind, body, quotation_version_id)
VALUES ('77777777-0000-0000-0000-000000000001', '33333333-0000-0000-0000-000000000003', 'quotation', 'Quotation: $85.00', '99999999-0000-0000-0000-000000000001');
SELECT pg_temp.t('C01 the provider posts a quotation card in the booking chat',
  EXISTS (SELECT 1 FROM messages WHERE kind = 'quotation' AND quotation_version_id = '99999999-0000-0000-0000-000000000001'));
SELECT pg_temp.t('C02 a quotation card must point to a quotation version',
  pg_temp.fails($$INSERT INTO messages (conversation_id, sender_id, kind, body)
                  VALUES ('77777777-0000-0000-0000-000000000001', '33333333-0000-0000-0000-000000000003', 'quotation', 'Quotation: $85.00')$$));
SELECT pg_temp.t('C03 a card cannot point to the quotation of another booking',
  pg_temp.fails($$INSERT INTO messages (conversation_id, sender_id, kind, body, quotation_version_id)
                  VALUES ('77777777-0000-0000-0000-000000000002', '33333333-0000-0000-0000-000000000003', 'quotation', 'x', '99999999-0000-0000-0000-000000000001')$$));
SELECT pg_temp.t('C04 the customer cannot post a quotation card',
  pg_temp.fails($$INSERT INTO messages (conversation_id, sender_id, kind, body, quotation_version_id)
                  VALUES ('77777777-0000-0000-0000-000000000001', '11111111-0000-0000-0000-000000000001', 'quotation', 'x', '99999999-0000-0000-0000-000000000001')$$));
SELECT pg_temp.t('C05 the customer can post a note about the quotation (their decision)', NOT
  pg_temp.fails($$INSERT INTO messages (conversation_id, sender_id, kind, body, quotation_version_id)
                  VALUES ('77777777-0000-0000-0000-000000000001', '11111111-0000-0000-0000-000000000001', 'system', 'Accepted the quotation (version 1).', '99999999-0000-0000-0000-000000000001')$$));
SELECT pg_temp.t('C06 a card cannot be moved to another chat later',
  pg_temp.fails($$UPDATE messages SET conversation_id = '77777777-0000-0000-0000-000000000002' WHERE kind = 'quotation'$$));
SELECT pg_temp.t('C07 a photo message needs its photo',
  pg_temp.fails($$INSERT INTO messages (conversation_id, sender_id, kind, body)
                  VALUES ('77777777-0000-0000-0000-000000000001', '11111111-0000-0000-0000-000000000001', 'photo', 'no photo')$$));
SELECT pg_temp.t('C08 ordinary text messages still work', NOT
  pg_temp.fails($$INSERT INTO messages (conversation_id, sender_id, body)
                  VALUES ('77777777-0000-0000-0000-000000000001', '11111111-0000-0000-0000-000000000001', 'Thanks!')$$));
SELECT pg_temp.t('C09 a stranger still cannot write in the chat',
  pg_temp.fails($$INSERT INTO users (id, phone) VALUES ('22222222-0000-0000-0000-000000000002', '+85512000002');
                  INSERT INTO messages (conversation_id, sender_id, body) VALUES ('77777777-0000-0000-0000-000000000001', '22222222-0000-0000-0000-000000000002', 'hi')$$));

SELECT n, name, CASE WHEN ok THEN 'PASS' ELSE 'FAIL' END AS result, detail FROM r ORDER BY n;
SELECT count(*) FILTER (WHERE ok) AS passed, count(*) FILTER (WHERE NOT ok) AS failed FROM r;
ROLLBACK;
