-- CamCare schema tests. Run after camcare-schema.sql and db/migrations/002_auth.sql and 003_marketplace.sql, on an empty copy of the database:
--   psql -v ON_ERROR_STOP=1 -f camcare-schema-tests.sql <database>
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

-- ---------- Setup ----------
INSERT INTO users (id, phone, display_name) VALUES
  ('11111111-1111-1111-1111-111111111111', '+85511000001', 'Customer One'),
  ('44444444-4444-4444-4444-444444444444', '+85511000004', 'Customer Two'),
  ('22222222-2222-2222-2222-222222222222', '+85511000002', 'Verified Provider'),
  ('33333333-3333-3333-3333-333333333333', '+85511000003', 'Pending Provider'),
  ('55555555-5555-5555-5555-555555555555', '+85511000005', 'Admin');
INSERT INTO customer_profiles (user_id) VALUES
  ('11111111-1111-1111-1111-111111111111'), ('44444444-4444-4444-4444-444444444444'), ('22222222-2222-2222-2222-222222222222');
INSERT INTO provider_profiles (user_id, business_name, provider_type, status) VALUES
  ('22222222-2222-2222-2222-222222222222', 'Verified Air Care', 'individual', 'verified'),
  ('33333333-3333-3333-3333-333333333333', 'Pending Air Care', 'individual', 'pending');
INSERT INTO services (id, provider_id, category_id, title_en, booking_type, price_model)
  SELECT 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa', '22222222-2222-2222-2222-222222222222', id, 'AC leak repair', 'quote_based', 'quote'
  FROM categories WHERE name_en = 'AC repair and service';
INSERT INTO addresses (id, customer_id, line, district) VALUES
  ('bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb', '11111111-1111-1111-1111-111111111111', '[Street]', 'Daun Penh');
INSERT INTO bookings (id, customer_id, provider_id, service_id, address_line, address_district, booking_type, scheduled_start, scheduled_end)
VALUES ('b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1', '11111111-1111-1111-1111-111111111111', '22222222-2222-2222-2222-222222222222',
        'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa', '[Street]', 'Daun Penh', 'quote_based',
        '2026-12-07 09:00+07', '2026-12-07 10:00+07');

-- ---------- Booking rules ----------
SELECT pg_temp.expect_true('T01 booking code is generated as CC-number',
  $q$SELECT code LIKE 'CC-%' FROM bookings WHERE id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1'$q$);
SELECT pg_temp.expect_true('T02 creating a booking writes the first history row',
  $q$SELECT count(*) = 1 FROM booking_status_history WHERE booking_id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1' AND from_status IS NULL$q$);
SELECT pg_temp.expect_error('T03 an unverified provider cannot receive a booking',
  $b$INSERT INTO bookings (customer_id, provider_id, service_id, address_line, address_district, booking_type)
     VALUES ('11111111-1111-1111-1111-111111111111', '33333333-3333-3333-3333-333333333333', 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa', 'x', 'x', 'quote_based');$b$);
SELECT pg_temp.expect_error('T04 a user cannot book themselves',
  $b$INSERT INTO bookings (customer_id, provider_id, service_id, address_line, address_district, booking_type)
     VALUES ('22222222-2222-2222-2222-222222222222', '22222222-2222-2222-2222-222222222222', 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa', 'x', 'x', 'quote_based');$b$);
SELECT pg_temp.expect_error('T05 an illegal status jump (requested to paid) is rejected',
  $b$UPDATE bookings SET status = 'paid' WHERE id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1';$b$);
SELECT pg_temp.expect_ok('T06 the legal path requested, accepted, inspection, quoted works',
  $b$UPDATE bookings SET status = 'accepted' WHERE id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1';
     UPDATE bookings SET status = 'inspection_scheduled' WHERE id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1';
     UPDATE bookings SET status = 'quoted' WHERE id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1';$b$);
SELECT pg_temp.expect_true('T07 every status change is logged by the database',
  $q$SELECT count(*) = 4 FROM booking_status_history WHERE booking_id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1'$q$);
SELECT pg_temp.expect_error('T08 waiting for payment needs an agreed total',
  $b$UPDATE bookings SET status = 'payment_pending' WHERE id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1';$b$);
-- Since 008 commission is on labour only, so it may be below rate x total, but never above it (12% of 85 is 10.20).
SELECT pg_temp.expect_error('T09 a commission above the rate of the total is rejected',
  $b$UPDATE bookings SET subtotal = 85, total = 85, commission_rate = 12, commission_amount = 10.50
     WHERE id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1';$b$);

-- ---------- Quotation rules ----------
INSERT INTO quotations (id, booking_id) VALUES ('c0c0c0c0-c0c0-c0c0-c0c0-c0c0c0c0c0c0', 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1');
SELECT pg_temp.expect_ok('T10 a version whose total equals its lines is accepted',
  $b$INSERT INTO quotation_versions (id, quotation_id, version_no, total, valid_until)
       VALUES ('d1d1d1d1-d1d1-d1d1-d1d1-d1d1d1d1d1d1', 'c0c0c0c0-c0c0-c0c0-c0c0-c0c0c0c0c0c0', 1, 85.00, now() + interval '3 days');
     INSERT INTO quotation_line_items (version_id, kind, description, quantity, unit_price, amount) VALUES
       ('d1d1d1d1-d1d1-d1d1-d1d1-d1d1d1d1d1d1', 'labor', 'Labor', 1.5, 30.00, 45.00),
       ('d1d1d1d1-d1d1-d1d1-d1d1-d1d1d1d1d1d1', 'material', 'Drain pipe', 1, 30.00, 30.00),
       ('d1d1d1d1-d1d1-d1d1-d1d1-d1d1d1d1d1d1', 'inspection', 'Inspection fee', 1, 10.00, 10.00);
     SET CONSTRAINTS ALL IMMEDIATE;$b$);
SELECT pg_temp.expect_error('T11 a version whose total differs from its lines is rejected',
  $b$INSERT INTO quotation_versions (id, quotation_id, version_no, status, total, valid_until)
       VALUES ('d2d2d2d2-d2d2-d2d2-d2d2-d2d2d2d2d2d2', 'c0c0c0c0-c0c0-c0c0-c0c0-c0c0c0c0c0c0', 2, 'superseded', 90.00, now() + interval '3 days');
     INSERT INTO quotation_line_items (version_id, kind, description, quantity, unit_price, amount)
       VALUES ('d2d2d2d2-d2d2-d2d2-d2d2-d2d2d2d2d2d2', 'labor', 'Labor', 1, 85.00, 85.00);
     SET CONSTRAINTS ALL IMMEDIATE;$b$);
SELECT pg_temp.expect_error('T12 a line amount that is not quantity times price is rejected',
  $b$INSERT INTO quotation_line_items (version_id, kind, description, quantity, unit_price, amount)
     VALUES ('d1d1d1d1-d1d1-d1d1-d1d1-d1d1d1d1d1d1', 'extra', 'Wrong', 2, 10.00, 25.00);$b$);
SELECT pg_temp.expect_error('T13 a sent quotation price cannot be edited',
  $b$UPDATE quotation_versions SET total = 60 WHERE id = 'd1d1d1d1-d1d1-d1d1-d1d1-d1d1d1d1d1d1';$b$);
SELECT pg_temp.expect_error('T14 a quotation line cannot be edited or removed',
  $b$DELETE FROM quotation_line_items WHERE version_id = 'd1d1d1d1-d1d1-d1d1-d1d1-d1d1d1d1d1d1';$b$);
SELECT pg_temp.expect_error('T15 a quotation version cannot be deleted',
  $b$DELETE FROM quotation_versions WHERE id = 'd1d1d1d1-d1d1-d1d1-d1d1-d1d1d1d1d1d1';$b$);
SELECT pg_temp.expect_error('T16 two pending versions of one quotation are rejected',
  $b$INSERT INTO quotation_versions (quotation_id, version_no, total, valid_until)
     VALUES ('c0c0c0c0-c0c0-c0c0-c0c0-c0c0c0c0c0c0', 3, 0, now() + interval '3 days');$b$);
SELECT pg_temp.expect_ok('T17 the status of a version can change (superseded, then accepted)',
  $b$UPDATE quotation_versions SET status = 'accepted' WHERE id = 'd1d1d1d1-d1d1-d1d1-d1d1-d1d1d1d1d1d1';$b$);

-- ---------- Money and slots ----------
SELECT pg_temp.expect_ok('T18 the agreed total and the correct commission are accepted',
  $b$UPDATE bookings SET subtotal = 85, total = 85, commission_rate = 12, commission_amount = 10.20,
       accepted_version_id = 'd1d1d1d1-d1d1-d1d1-d1d1-d1d1d1d1d1d1'
     WHERE id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1';
     UPDATE bookings SET status = 'payment_pending' WHERE id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1';$b$);
SELECT pg_temp.expect_error('T19 two bookings holding the same provider slot are rejected',
  $b$INSERT INTO bookings (customer_id, provider_id, service_id, address_line, address_district, booking_type, status, scheduled_start, scheduled_end)
     VALUES ('44444444-4444-4444-4444-444444444444', '22222222-2222-2222-2222-222222222222', 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa', 'x', 'x', 'quote_based',
             'payment_pending', '2026-12-07 09:30+07', '2026-12-07 10:30+07');$b$);
SELECT pg_temp.expect_ok('T20 a later, non-overlapping slot is accepted',
  $b$INSERT INTO bookings (customer_id, provider_id, service_id, address_line, address_district, booking_type, status, scheduled_start, scheduled_end)
     VALUES ('44444444-4444-4444-4444-444444444444', '22222222-2222-2222-2222-222222222222', 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa', 'x', 'x', 'quote_based',
             'requested', '2026-12-07 09:30+07', '2026-12-07 10:30+07');$b$);
SELECT pg_temp.expect_error('T21 the booking cannot be paid before a payment succeeded',
  $b$UPDATE bookings SET status = 'paid' WHERE id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1';$b$);
SELECT pg_temp.expect_error('T22 a payment that differs from the booking total is rejected',
  $b$INSERT INTO payments (booking_id, gateway, idempotency_key, method, amount)
     VALUES ('b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1', 'aba_payway', 'key-wrong', 'card', 80.00);$b$);
SELECT pg_temp.expect_ok('T23 a payment that matches the total is accepted and the booking becomes paid',
  $b$INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount)
       VALUES ('e1e1e1e1-e1e1-e1e1-e1e1-e1e1e1e1e1e1', 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1', 'aba_payway', 'key-1', 'card', 85.00);
     UPDATE payments SET status = 'succeeded', paid_at = now(), gateway_ref = 'ref-1' WHERE id = 'e1e1e1e1-e1e1-e1e1-e1e1-e1e1e1e1e1e1';
     UPDATE bookings SET status = 'paid' WHERE id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1';$b$);
SELECT pg_temp.expect_error('T24 the same idempotency key cannot create a second payment',
  $b$INSERT INTO payments (booking_id, gateway, idempotency_key, method, amount)
     VALUES ('b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1', 'aba_payway', 'key-1', 'card', 85.00);$b$);
SELECT pg_temp.expect_ok('T25 a webhook event is recorded once',
  $b$INSERT INTO payment_events (payment_id, gateway_event_id, payload) VALUES ('e1e1e1e1-e1e1-e1e1-e1e1-e1e1e1e1e1e1', 'evt-1', '{}');$b$);
SELECT pg_temp.expect_error('T26 a repeated webhook event is rejected',
  $b$INSERT INTO payment_events (payment_id, gateway_event_id, payload) VALUES ('e1e1e1e1-e1e1-e1e1-e1e1-e1e1e1e1e1e1', 'evt-1', '{}');$b$);
SELECT pg_temp.expect_ok('T27 ledger entries can be added',
  $b$INSERT INTO ledger_entries (account_type, booking_id, payment_id, entry_type, direction, amount)
     VALUES ('customer', 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1', 'e1e1e1e1-e1e1-e1e1-e1e1-e1e1e1e1e1e1', 'customer_payment', 'debit', 85.00);$b$);
SELECT pg_temp.expect_error('T28 a ledger entry cannot be changed',
  $b$UPDATE ledger_entries SET amount = 1;$b$);
SELECT pg_temp.expect_error('T29 a ledger entry cannot be deleted',
  $b$DELETE FROM ledger_entries;$b$);
SELECT pg_temp.expect_error('T30 the application role has no right to update the ledger',
  $b$SET LOCAL ROLE camcare_app; UPDATE ledger_entries SET amount = 1;$b$);
SELECT pg_temp.expect_error('T31 the application role cannot delete a booking',
  $b$SET LOCAL ROLE camcare_app; DELETE FROM bookings;$b$);
SELECT pg_temp.expect_error('T32 an audit log entry cannot be changed',
  $b$INSERT INTO audit_logs (actor_id, action, entity_type) VALUES ('55555555-5555-5555-5555-555555555555', 'test', 'booking');
     UPDATE audit_logs SET action = 'changed';$b$);

-- ---------- Completion, reviews and disputes ----------
SELECT pg_temp.expect_error('T33 a review before completion is rejected',
  $b$INSERT INTO reviews (booking_id, customer_id, provider_id, rating)
     VALUES ('b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1', '11111111-1111-1111-1111-111111111111', '22222222-2222-2222-2222-222222222222', 5);$b$);
SELECT pg_temp.expect_ok('T34 the booking can move on to completed',
  $b$UPDATE bookings SET status = 'in_progress' WHERE id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1';
     UPDATE bookings SET status = 'awaiting_confirmation' WHERE id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1';
     UPDATE bookings SET status = 'completed' WHERE id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1';$b$);
SELECT pg_temp.expect_error('T35 a review by another customer is rejected',
  $b$INSERT INTO reviews (booking_id, customer_id, provider_id, rating)
     VALUES ('b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1', '44444444-4444-4444-4444-444444444444', '22222222-2222-2222-2222-222222222222', 5);$b$);
SELECT pg_temp.expect_error('T36 a rating of 6 is rejected',
  $b$INSERT INTO reviews (booking_id, customer_id, provider_id, rating)
     VALUES ('b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1', '11111111-1111-1111-1111-111111111111', '22222222-2222-2222-2222-222222222222', 6);$b$);
SELECT pg_temp.expect_ok('T37 the customer of a completed booking can review it',
  $b$INSERT INTO reviews (booking_id, customer_id, provider_id, rating)
     VALUES ('b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1', '11111111-1111-1111-1111-111111111111', '22222222-2222-2222-2222-222222222222', 5);$b$);
SELECT pg_temp.expect_true('T38 the provider rating summary is updated',
  $q$SELECT rating_count = 1 AND rating_avg = 5 FROM provider_profiles WHERE user_id = '22222222-2222-2222-2222-222222222222'$q$);
SELECT pg_temp.expect_error('T39 a second review of the same booking is rejected',
  $b$INSERT INTO reviews (booking_id, customer_id, provider_id, rating)
     VALUES ('b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1', '11111111-1111-1111-1111-111111111111', '22222222-2222-2222-2222-222222222222', 4);$b$);
SELECT pg_temp.expect_ok('T40 a dispute can be opened on a completed booking',
  $b$INSERT INTO disputes (booking_id, opened_by, reason) VALUES ('b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1', '11111111-1111-1111-1111-111111111111', 'Still leaking');$b$);
SELECT pg_temp.expect_error('T41 a second open dispute on the same booking is rejected',
  $b$INSERT INTO disputes (booking_id, opened_by, reason) VALUES ('b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1', '11111111-1111-1111-1111-111111111111', 'Again');$b$);
SELECT pg_temp.expect_error('T42 a resolved dispute needs a decision, an admin and a time',
  $b$UPDATE disputes SET status = 'resolved';$b$);
SELECT pg_temp.expect_ok('T43 a dispute resolved with all details is accepted',
  $b$UPDATE disputes SET status = 'resolved', decision = 'refund', refund_amount = 85,
       decided_by = '55555555-5555-5555-5555-555555555555', decided_at = now();$b$);

-- ---------- Messaging ----------
SELECT pg_temp.expect_ok('T44 a conversation for a booking is accepted for its own parties',
  $b$INSERT INTO conversations (id, booking_id, customer_id, provider_id)
     VALUES ('f1f1f1f1-f1f1-f1f1-f1f1-f1f1f1f1f1f1', 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1',
             '11111111-1111-1111-1111-111111111111', '22222222-2222-2222-2222-222222222222');$b$);
SELECT pg_temp.expect_error('T45 a conversation with the wrong customer is rejected',
  $b$INSERT INTO conversations (booking_id, customer_id, provider_id)
     VALUES ('b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1', '44444444-4444-4444-4444-444444444444', '22222222-2222-2222-2222-222222222222');$b$);
SELECT pg_temp.expect_ok('T46 a participant can write a message',
  $b$INSERT INTO messages (conversation_id, sender_id, body) VALUES ('f1f1f1f1-f1f1-f1f1-f1f1-f1f1f1f1f1f1', '11111111-1111-1111-1111-111111111111', 'Hello');$b$);
SELECT pg_temp.expect_error('T47 someone outside the conversation cannot write a message',
  $b$INSERT INTO messages (conversation_id, sender_id, body) VALUES ('f1f1f1f1-f1f1-f1f1-f1f1-f1f1f1f1f1f1', '44444444-4444-4444-4444-444444444444', 'Hi');$b$);
SELECT pg_temp.expect_error('T48 an empty message is rejected',
  $b$INSERT INTO messages (conversation_id, sender_id) VALUES ('f1f1f1f1-f1f1-f1f1-f1f1-f1f1f1f1f1f1', '11111111-1111-1111-1111-111111111111');$b$);
SELECT pg_temp.expect_ok('T49 one enquiry chat per customer and provider is accepted',
  $b$INSERT INTO conversations (customer_id, provider_id) VALUES ('44444444-4444-4444-4444-444444444444', '22222222-2222-2222-2222-222222222222');$b$);
SELECT pg_temp.expect_error('T50 a second enquiry chat for the same pair is rejected',
  $b$INSERT INTO conversations (customer_id, provider_id) VALUES ('44444444-4444-4444-4444-444444444444', '22222222-2222-2222-2222-222222222222');$b$);

-- ---------- Smaller integrity rules ----------
SELECT pg_temp.expect_error('T51 a user needs a phone number or an email',
  $b$INSERT INTO users (display_name) VALUES ('Nobody');$b$);
SELECT pg_temp.expect_error('T52 working hours must end after they start',
  $b$INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('22222222-2222-2222-2222-222222222222', 1, '17:00', '09:00');$b$);
SELECT pg_temp.expect_error('T53 time off must end after it starts',
  $b$INSERT INTO time_off (provider_id, starts_at, ends_at) VALUES ('22222222-2222-2222-2222-222222222222', now(), now() - interval '1 hour');$b$);
SELECT pg_temp.expect_error('T54 a percent promo above 100 is rejected',
  $b$INSERT INTO promo_codes (code, type, value) VALUES ('TOOMUCH', 'percent', 150);$b$);
SELECT pg_temp.expect_error('T55 a global commission rule cannot have a scope id',
  $b$INSERT INTO commission_rules (scope, scope_id, effective_from) VALUES ('global', gen_random_uuid(), now());$b$);
SELECT pg_temp.expect_error('T56 a rejected document needs a reason',
  $b$INSERT INTO provider_documents (provider_id, doc_type, file_key, status) VALUES ('33333333-3333-3333-3333-333333333333', 'national_id', 'k', 'rejected');$b$);
SELECT pg_temp.expect_error('T57 a negative payout is rejected',
  $b$INSERT INTO payout_accounts (id, provider_id, type, account_name, protected_ref) VALUES ('a1a1a1a1-a1a1-a1a1-a1a1-a1a1a1a1a1a1', '22222222-2222-2222-2222-222222222222', 'bank', 'x', 'tok');
     INSERT INTO payouts (provider_id, account_id, amount) VALUES ('22222222-2222-2222-2222-222222222222', 'a1a1a1a1-a1a1-a1a1-a1a1-a1a1a1a1a1a1', -5);$b$);
SELECT pg_temp.expect_error('T58 a fixed-price service needs a price',
  $b$INSERT INTO services (provider_id, category_id, title_en, booking_type, price_model)
     SELECT '22222222-2222-2222-2222-222222222222', id, 'No price', 'fixed_price', 'fixed' FROM categories LIMIT 1;$b$);
SELECT pg_temp.expect_true('T59 the seed holds four categories, a 12 percent global commission and the status rules',
  $q$SELECT (SELECT count(*) FROM categories) = 4
        AND (SELECT rate_percent FROM commission_rules WHERE scope = 'global') = 12
        AND (SELECT count(*) FROM booking_status_transitions) > 20$q$);

-- ---------- Authentication rules (migration 002) ----------
SELECT pg_temp.expect_error('T60 a negative OTP attempt count is rejected',
  $b$INSERT INTO otp_challenges (phone, code_hash, expires_at, attempts) VALUES ('+85512000001', 'x', now() + interval '5 minutes', -1);$b$);
SELECT pg_temp.expect_error('T61 an OTP that expires before it was created is rejected',
  $b$INSERT INTO otp_challenges (phone, code_hash, expires_at) VALUES ('+85512000001', 'x', now() - interval '1 minute');$b$);
SELECT pg_temp.expect_error('T62 an authenticator cannot be enabled without a secret',
  $b$UPDATE users SET totp_enabled_at = now() WHERE id = '55555555-5555-5555-5555-555555555555';$b$);
SELECT pg_temp.expect_error('T63 a refresh token cannot name a successor without being revoked',
  $b$INSERT INTO refresh_tokens (user_id, token_hash, family_id, expires_at, replaced_by)
     VALUES ('11111111-1111-1111-1111-111111111111', 'h1', gen_random_uuid(), now() + interval '1 day', gen_random_uuid());$b$);
SELECT pg_temp.expect_error('T64 a verified provider cannot go back to pending',
  $b$UPDATE provider_profiles SET status = 'pending' WHERE user_id = '22222222-2222-2222-2222-222222222222';$b$);
SELECT pg_temp.expect_ok('T65 a pending provider can be verified, and the time is filled in',
  $b$UPDATE provider_profiles SET status = 'verified' WHERE user_id = '33333333-3333-3333-3333-333333333333';$b$);
SELECT pg_temp.expect_true('T66 the verification time was set by the database',
  $q$SELECT verified_at IS NOT NULL FROM provider_profiles WHERE user_id = '33333333-3333-3333-3333-333333333333'$q$);
SELECT pg_temp.expect_error('T67 a provider cannot skip from draft to verified',
  $b$INSERT INTO provider_profiles (user_id, business_name, provider_type) VALUES ('44444444-4444-4444-4444-444444444444', 'Draft Co', 'individual');
     UPDATE provider_profiles SET status = 'verified' WHERE user_id = '44444444-4444-4444-4444-444444444444';$b$);

-- ---------- Marketplace rules (migration 003) ----------
SELECT pg_temp.expect_true('T68 the database records when a booking entered its status',
  $q$SELECT status_changed_at >= created_at FROM bookings WHERE id = 'b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b1b1'$q$);
SELECT pg_temp.expect_ok('T69 a status change refreshes status_changed_at',
  $b$INSERT INTO bookings (id, customer_id, provider_id, service_id, address_line, address_district, booking_type, status_changed_at)
       VALUES ('b2b2b2b2-b2b2-b2b2-b2b2-b2b2b2b2b2b2', '44444444-4444-4444-4444-444444444444', '22222222-2222-2222-2222-222222222222',
               'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa', 'x', 'x', 'quote_based', now() - interval '3 hours');
     UPDATE bookings SET status = 'accepted' WHERE id = 'b2b2b2b2-b2b2-b2b2-b2b2-b2b2b2b2b2b2';$b$);
SELECT pg_temp.expect_true('T70 the new status time is recent',
  $q$SELECT status_changed_at > now() - interval '1 minute' FROM bookings WHERE id = 'b2b2b2b2-b2b2-b2b2-b2b2-b2b2b2b2b2b2'$q$);
SELECT pg_temp.expect_error('T71 the currency of a sent quotation version cannot change',
  $b$UPDATE quotation_versions SET currency = 'KHR' WHERE id = 'd1d1d1d1-d1d1-d1d1-d1d1-d1d1d1d1d1d1';$b$);
SELECT pg_temp.expect_error('T72 a lower-case currency on a quotation line is rejected',
  $b$INSERT INTO quotation_line_items (version_id, kind, description, quantity, unit_price, amount, currency)
     VALUES ('d1d1d1d1-d1d1-d1d1-d1d1-d1d1d1d1d1d1', 'extra', 'x', 1, 1, 1, 'usd');$b$);

-- ---------- Report ----------
SELECT n, CASE WHEN ok THEN 'PASS' ELSE 'FAIL' END AS result, name, left(detail, 90) AS detail FROM test_results ORDER BY n;
SELECT count(*) FILTER (WHERE ok) AS passed, count(*) FILTER (WHERE NOT ok) AS failed, count(*) AS total FROM test_results;

ROLLBACK;
