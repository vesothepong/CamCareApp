-- Hides all CamCare demo data (accounts with an @camcare.test email). Run when your real providers are in.
-- Nothing is deleted, so past bookings, payments and reviews stay consistent; demo accounts just can't sign in or be found.
BEGIN;
UPDATE services SET is_active = false
  WHERE provider_id IN (SELECT id FROM users WHERE email LIKE '%@camcare.test');
UPDATE provider_profiles SET status = 'suspended'
  WHERE status = 'verified' AND user_id IN (SELECT id FROM users WHERE email LIKE '%@camcare.test');
-- Suspended, not deleted: deleting an account also empties its name and email, and the jobs still show them.
UPDATE users SET status = 'suspended'
  WHERE email LIKE '%@camcare.test' AND status = 'active';
DELETE FROM refresh_tokens WHERE user_id IN (SELECT id FROM users WHERE email LIKE '%@camcare.test');
COMMIT;
SELECT 'Demo data hidden: ' || count(*) || ' accounts' AS result FROM users WHERE email LIKE '%@camcare.test' AND status = 'suspended';
