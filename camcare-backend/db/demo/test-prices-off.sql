-- Puts back the real prices that test-prices-on.sql kept. A price that was changed by hand meanwhile stays as it is.
BEGIN;
CREATE TABLE IF NOT EXISTS test_service_prices (
  service_id uuid PRIMARY KEY,
  real_price numeric(12,2) NOT NULL);
UPDATE services s SET base_price = t.real_price
  FROM test_service_prices t
  WHERE t.service_id = s.id AND s.base_price = CASE s.currency WHEN 'KHR' THEN 100 ELSE 0.01 END;
DROP TABLE test_service_prices;
COMMIT;
SELECT 'Real prices are back. Lowest price: ' || min(base_price) AS result FROM services;
