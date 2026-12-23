-- LOCAL TESTING ONLY: every service costs $0.01 (100 riel for a service priced in riel), to test real KHQR payments cheaply.
-- The real prices are kept in test_service_prices; put them back with test-prices-off.sql. Safe to run more than once.
BEGIN;
CREATE TABLE IF NOT EXISTS test_service_prices (
  service_id uuid PRIMARY KEY,
  real_price numeric(12,2) NOT NULL);
INSERT INTO test_service_prices (service_id, real_price)
  SELECT id, base_price FROM services
  WHERE base_price IS NOT NULL AND base_price <> CASE currency WHEN 'KHR' THEN 100 ELSE 0.01 END
  ON CONFLICT (service_id) DO NOTHING;
UPDATE services SET base_price = CASE currency WHEN 'KHR' THEN 100 ELSE 0.01 END
  WHERE id IN (SELECT service_id FROM test_service_prices);
COMMIT;
SELECT 'Test prices on: ' || count(*) || ' services' AS result FROM test_service_prices;
