-- Tests for migration 011 (deleted accounts, commission changes). Run after the schema and migrations 002 to 011,
-- on an empty copy:  psql -v ON_ERROR_STOP=1 -f camcare-accounts-tests.sql <database>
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

-- ---------- Setup: a customer and a provider ----------
INSERT INTO users (id, phone, email, password_hash, display_name) VALUES
  ('b1000000-0000-4000-8000-000000000001', '+85512910001', 'srey@example.com', 'hash', 'Srey Pov'),
  ('b1000000-0000-4000-8000-000000000002', '+85512910002', 'dara@example.com', 'hash', 'Dara Chan'),
  ('b1000000-0000-4000-8000-000000000003', NULL, 'admin@example.com', 'hash', 'Admin');
INSERT INTO customer_profiles (user_id) VALUES ('b1000000-0000-4000-8000-000000000001');
INSERT INTO addresses (id, customer_id, line, district) VALUES ('b2000000-0000-4000-8000-000000000001', 'b1000000-0000-4000-8000-000000000001', 'House 12, Street 51', 'Toul Kork');
INSERT INTO provider_profiles (user_id, business_name, provider_type, status) VALUES ('b1000000-0000-4000-8000-000000000002', 'Dara Cool Air', 'individual', 'draft');

-- ---------- Deleted accounts ----------
SELECT pg_temp.expect_error('A01 an account still needs a phone or an email while it is active',
  $b$UPDATE users SET phone = NULL, email = NULL WHERE id = 'b1000000-0000-4000-8000-000000000001';$b$);
SELECT pg_temp.expect_error('A02 a deleted account cannot keep its email or name',
  $b$UPDATE users SET status = 'deleted', deleted_at = now(), phone = NULL WHERE id = 'b1000000-0000-4000-8000-000000000001';$b$);
SELECT pg_temp.expect_error('A03 an active account cannot carry a deletion time',
  $b$UPDATE users SET deleted_at = now() WHERE id = 'b1000000-0000-4000-8000-000000000001';$b$);
SELECT pg_temp.expect_ok('A04 anonymising the customer works: no phone, email or password, named "Deleted user"',
  $b$UPDATE users SET display_name = 'Deleted user', phone = NULL, email = NULL, password_hash = NULL, status = 'deleted', deleted_at = now()
     WHERE id = 'b1000000-0000-4000-8000-000000000001';
     UPDATE customer_profiles SET default_address_id = NULL WHERE user_id = 'b1000000-0000-4000-8000-000000000001';
     DELETE FROM addresses WHERE customer_id = 'b1000000-0000-4000-8000-000000000001';$b$);
SELECT pg_temp.expect_error('A05 a deleted account cannot be brought back',
  $b$UPDATE users SET status = 'active', deleted_at = NULL, email = 'srey@example.com', display_name = 'Srey' WHERE id = 'b1000000-0000-4000-8000-000000000001';$b$);
SELECT pg_temp.expect_ok('A06 its email can be used for a new account',
  $b$INSERT INTO users (phone, email, display_name) VALUES ('+85512910009', 'srey@example.com', 'Srey again');$b$);
SELECT pg_temp.expect_error('A07 a draft provider cannot jump to suspended while the account is active',
  $b$UPDATE provider_profiles SET status = 'suspended' WHERE user_id = 'b1000000-0000-4000-8000-000000000002';$b$);
SELECT pg_temp.expect_ok('A08 once the account is deleted, the provider leaves search from any state (draft here)',
  $b$UPDATE users SET display_name = 'Deleted user', phone = NULL, email = NULL, password_hash = NULL, status = 'deleted', deleted_at = now()
     WHERE id = 'b1000000-0000-4000-8000-000000000002';
     UPDATE provider_profiles SET business_name = 'Deleted provider', bio = NULL, status = 'suspended' WHERE user_id = 'b1000000-0000-4000-8000-000000000002';$b$);
SELECT pg_temp.expect_error('A09 a deleted provider cannot be verified again',
  $b$UPDATE provider_profiles SET status = 'verified' WHERE user_id = 'b1000000-0000-4000-8000-000000000002';$b$);
SELECT pg_temp.expect_true('A10 the rows stay (records keep pointing to them)',
  $b$SELECT count(*) = 2 FROM users WHERE status = 'deleted'$b$);

-- ---------- Commission changes ----------
SELECT pg_temp.expect_ok('A11 a new global rate is added with who changed it and why',
  $b$INSERT INTO commission_rules (scope, scope_id, rate_percent, effective_from, changed_by, note)
     VALUES ('global', NULL, 10.00, now() + interval '1 second', 'b1000000-0000-4000-8000-000000000003', 'Launch offer');$b$);
SELECT pg_temp.expect_error('A12 a rate over 100 percent is refused',
  $b$INSERT INTO commission_rules (scope, scope_id, rate_percent, effective_from) VALUES ('global', NULL, 120, now());$b$);
SELECT pg_temp.expect_true('A13 the older rate stays as history',
  $b$SELECT count(*) >= 2 FROM commission_rules WHERE scope = 'global'$b$);

SELECT n, CASE WHEN ok THEN 'PASS' ELSE 'FAIL' END AS result, name, detail FROM test_results ORDER BY n;
SELECT count(*) FILTER (WHERE ok) AS passed, count(*) FILTER (WHERE NOT ok) AS failed FROM test_results;
ROLLBACK;
