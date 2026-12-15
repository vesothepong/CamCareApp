-- CamCare migration 004: every customer has a customer profile.
-- Bookings, addresses, conversations and reviews point to customer_profiles, but sign-up only wrote users and user_roles,
-- so the first booking of a new customer failed. From now on the database creates the profile when the role is given.
-- Apply after 003_marketplace.sql:  psql -v ON_ERROR_STOP=1 -f db/migrations/004_customer_profiles.sql <database>

CREATE FUNCTION ensure_customer_profile() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.role = 'customer' THEN
    INSERT INTO customer_profiles (user_id) VALUES (NEW.user_id) ON CONFLICT (user_id) DO NOTHING;
  END IF;
  RETURN NEW;
END $$;

CREATE TRIGGER user_roles_customer_profile AFTER INSERT ON user_roles
  FOR EACH ROW EXECUTE FUNCTION ensure_customer_profile();

-- Customers who signed up before this migration.
INSERT INTO customer_profiles (user_id)
SELECT ur.user_id FROM user_roles ur WHERE ur.role = 'customer'
ON CONFLICT (user_id) DO NOTHING;
