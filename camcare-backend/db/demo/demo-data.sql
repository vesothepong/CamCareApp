-- CamCare demo data for LOCAL TESTING ONLY. Never run on the live database.
-- Every demo account uses an @camcare.test email and the password CamCare-Demo-2026.
-- Safe to run more than once. Remove with hide-demo-data.sql.
BEGIN;

-- Khmer names for the launch categories (kept if the admin already set one).
UPDATE categories SET name_km = 'ជួសជុល និងថែទាំម៉ាស៊ីនត្រជាក់' WHERE name_en = 'AC repair and service' AND name_km IS NULL;
UPDATE categories SET name_km = 'ប្រព័ន្ធទឹក' WHERE name_en = 'Plumbing' AND name_km IS NULL;
UPDATE categories SET name_km = 'អគ្គិសនី' WHERE name_en = 'Electrical' AND name_km IS NULL;
UPDATE categories SET name_km = 'សម្អាតផ្ទះ' WHERE name_en = 'Home cleaning' AND name_km IS NULL;
-- Two later categories, switched off until providers join them.
INSERT INTO categories (name_en, name_km, default_booking_type, is_active, sort_order) VALUES ('Water pump and tank', 'ម៉ាស៊ីនបូម និងធុងទឹក', 'quote_based', false, 5), ('Pest control', 'កម្ចាត់សត្វល្អិត', 'fixed_price', false, 6) ON CONFLICT (name_en) DO NOTHING;

-- Provider: Sokha Cool Service
INSERT INTO users (id, email, phone, password_hash, display_name, language, phone_verified_at) VALUES ('de300000-0000-4000-8000-000100000001', 'sokha.cool@camcare.test', '+85510000201', 'pbkdf2-sha512$210000$Y1XaeK6UnAe9WW19AVN4jQ==$q67JX1ybdD8d9cTlXbUyHCKWxu4qFA8OGecJ5C2CJ+k=', 'Sokha Cool Service', 'km', now()) ON CONFLICT (id) DO NOTHING;
INSERT INTO user_roles (user_id, role) VALUES ('de300000-0000-4000-8000-000100000001', 'provider') ON CONFLICT DO NOTHING;
INSERT INTO provider_profiles (user_id, business_name, provider_type, bio, status, verified_at, avg_response_minutes) VALUES ('de300000-0000-4000-8000-000100000001', 'Sokha Cool Service', 'company', 'Team of 3 technicians. 10 years with Daikin, Panasonic, Mitsubishi and LG. Free re-check within 7 days.', 'verified', now(), 15) ON CONFLICT (user_id) DO NOTHING;
INSERT INTO provider_categories (provider_id, category_id, status) VALUES ('de300000-0000-4000-8000-000100000001', (SELECT id FROM categories WHERE name_en = 'AC repair and service'), 'approved') ON CONFLICT DO NOTHING;
INSERT INTO provider_verifications (id, provider_id, status, decided_by, decision_note, decided_at) SELECT 'de300000-0000-4000-8000-000900000001', 'de300000-0000-4000-8000-000100000001', 'approved', r.user_id, 'Demo provider', now() FROM user_roles r WHERE r.role = 'admin' LIMIT 1 ON CONFLICT (id) DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000001', 'Toul Kork') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000001', 'Sen Sok') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000001', 'Prampir Makara') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000001', 'Russey Keo') ON CONFLICT DO NOTHING;
DELETE FROM working_hours WHERE provider_id = 'de300000-0000-4000-8000-000100000001';
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000001', 1, '08:00', '18:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000001', 2, '08:00', '18:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000001', 3, '08:00', '18:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000001', 4, '08:00', '18:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000001', 5, '08:00', '18:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000001', 6, '08:00', '18:00');
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000101', 'de300000-0000-4000-8000-000100000001', (SELECT id FROM categories WHERE name_en = 'AC repair and service'), 'AC cleaning (per unit)', 'លាងម៉ាស៊ីនត្រជាក់ (មួយគ្រឿង)', 'Indoor and outdoor unit washed, filters cleaned, drain pipe checked.', 'fixed_price', 'fixed', 12, 'USD', 60) ON CONFLICT (id) DO NOTHING;
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000102', 'de300000-0000-4000-8000-000100000001', (SELECT id FROM categories WHERE name_en = 'AC repair and service'), 'AC gas refill', 'បញ្ចូលហ្គាសម៉ាស៊ីនត្រជាក់', 'R32 or R410A gas top-up, pressure check and leak test.', 'fixed_price', 'fixed', 20, 'USD', 60) ON CONFLICT (id) DO NOTHING;
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000103', 'de300000-0000-4000-8000-000100000001', (SELECT id FROM categories WHERE name_en = 'AC repair and service'), 'AC not cooling: check and repair', 'ពិនិត្យម៉ាស៊ីនត្រជាក់មិនត្រជាក់', 'We find the problem first, then send you a price before any repair.', 'quote_based', 'quote', 8, 'USD', 45) ON CONFLICT (id) DO NOTHING;
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000104', 'de300000-0000-4000-8000-000100000001', (SELECT id FROM categories WHERE name_en = 'AC repair and service'), 'Install a new AC', 'តំឡើងម៉ាស៊ីនត្រជាក់ថ្មី', 'Wall unit up to 2 HP. Pipe, cable and bracket priced by length after a look.', 'quote_based', 'quote', 40, 'USD', 180) ON CONFLICT (id) DO NOTHING;

-- Provider: Dara AC Fix
INSERT INTO users (id, email, phone, password_hash, display_name, language, phone_verified_at) VALUES ('de300000-0000-4000-8000-000100000002', 'dara.acfix@camcare.test', '+85510000202', 'pbkdf2-sha512$210000$Y1XaeK6UnAe9WW19AVN4jQ==$q67JX1ybdD8d9cTlXbUyHCKWxu4qFA8OGecJ5C2CJ+k=', 'Dara AC Fix', 'km', now()) ON CONFLICT (id) DO NOTHING;
INSERT INTO user_roles (user_id, role) VALUES ('de300000-0000-4000-8000-000100000002', 'provider') ON CONFLICT DO NOTHING;
INSERT INTO provider_profiles (user_id, business_name, provider_type, bio, status, verified_at, avg_response_minutes) VALUES ('de300000-0000-4000-8000-000100000002', 'Dara AC Fix', 'individual', 'Independent AC technician in the city centre. Quick visits, honest prices.', 'verified', now(), 25) ON CONFLICT (user_id) DO NOTHING;
INSERT INTO provider_categories (provider_id, category_id, status) VALUES ('de300000-0000-4000-8000-000100000002', (SELECT id FROM categories WHERE name_en = 'AC repair and service'), 'approved') ON CONFLICT DO NOTHING;
INSERT INTO provider_verifications (id, provider_id, status, decided_by, decision_note, decided_at) SELECT 'de300000-0000-4000-8000-000900000002', 'de300000-0000-4000-8000-000100000002', 'approved', r.user_id, 'Demo provider', now() FROM user_roles r WHERE r.role = 'admin' LIMIT 1 ON CONFLICT (id) DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000002', 'Boeng Keng Kang') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000002', 'Chamkar Mon') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000002', 'Daun Penh') ON CONFLICT DO NOTHING;
DELETE FROM working_hours WHERE provider_id = 'de300000-0000-4000-8000-000100000002';
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000002', 0, '07:00', '17:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000002', 1, '07:00', '17:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000002', 2, '07:00', '17:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000002', 3, '07:00', '17:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000002', 4, '07:00', '17:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000002', 5, '07:00', '17:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000002', 6, '07:00', '17:00');
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000201', 'de300000-0000-4000-8000-000100000002', (SELECT id FROM categories WHERE name_en = 'AC repair and service'), 'AC cleaning (per unit)', 'លាងម៉ាស៊ីនត្រជាក់ (មួយគ្រឿង)', 'Full wash of the indoor unit, outdoor unit rinse.', 'fixed_price', 'fixed', 10, 'USD', 60) ON CONFLICT (id) DO NOTHING;
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000202', 'de300000-0000-4000-8000-000100000002', (SELECT id FROM categories WHERE name_en = 'AC repair and service'), 'AC gas refill', 'បញ្ចូលហ្គាសម៉ាស៊ីនត្រជាក់', 'Gas top-up with pressure check.', 'fixed_price', 'fixed', 18, 'USD', 60) ON CONFLICT (id) DO NOTHING;
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000203', 'de300000-0000-4000-8000-000100000002', (SELECT id FROM categories WHERE name_en = 'AC repair and service'), 'Move an AC to another room', 'ផ្លាស់ទីម៉ាស៊ីនត្រជាក់', 'Remove, move and reinstall. Extra pipe priced after a look.', 'quote_based', 'quote', 35, 'USD', 180) ON CONFLICT (id) DO NOTHING;

-- Provider: Vibol Plumbing
INSERT INTO users (id, email, phone, password_hash, display_name, language, phone_verified_at) VALUES ('de300000-0000-4000-8000-000100000003', 'vibol.plumbing@camcare.test', '+85510000203', 'pbkdf2-sha512$210000$Y1XaeK6UnAe9WW19AVN4jQ==$q67JX1ybdD8d9cTlXbUyHCKWxu4qFA8OGecJ5C2CJ+k=', 'Vibol Plumbing', 'km', now()) ON CONFLICT (id) DO NOTHING;
INSERT INTO user_roles (user_id, role) VALUES ('de300000-0000-4000-8000-000100000003', 'provider') ON CONFLICT DO NOTHING;
INSERT INTO provider_profiles (user_id, business_name, provider_type, bio, status, verified_at, avg_response_minutes) VALUES ('de300000-0000-4000-8000-000100000003', 'Vibol Plumbing', 'individual', 'Plumber for apartments and shophouses. Leaks, blocked drains, toilets and water heaters.', 'verified', now(), 20) ON CONFLICT (user_id) DO NOTHING;
INSERT INTO provider_categories (provider_id, category_id, status) VALUES ('de300000-0000-4000-8000-000100000003', (SELECT id FROM categories WHERE name_en = 'Plumbing'), 'approved') ON CONFLICT DO NOTHING;
INSERT INTO provider_verifications (id, provider_id, status, decided_by, decision_note, decided_at) SELECT 'de300000-0000-4000-8000-000900000003', 'de300000-0000-4000-8000-000100000003', 'approved', r.user_id, 'Demo provider', now() FROM user_roles r WHERE r.role = 'admin' LIMIT 1 ON CONFLICT (id) DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000003', 'Daun Penh') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000003', 'Prampir Makara') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000003', 'Chamkar Mon') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000003', 'Boeng Keng Kang') ON CONFLICT DO NOTHING;
DELETE FROM working_hours WHERE provider_id = 'de300000-0000-4000-8000-000100000003';
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000003', 1, '08:00', '17:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000003', 2, '08:00', '17:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000003', 3, '08:00', '17:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000003', 4, '08:00', '17:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000003', 5, '08:00', '17:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000003', 6, '08:00', '17:00');
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000301', 'de300000-0000-4000-8000-000100000003', (SELECT id FROM categories WHERE name_en = 'Plumbing'), 'Fix a leaking tap or pipe', 'ជួសជុលក្បាលរ៉ូប៊ីណេ ឬទុយោលេចទឹក', 'Small parts included. Larger pipe work priced on site.', 'fixed_price', 'fixed', 10, 'USD', 60) ON CONFLICT (id) DO NOTHING;
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000302', 'de300000-0000-4000-8000-000100000003', (SELECT id FROM categories WHERE name_en = 'Plumbing'), 'Unblock a sink or drain', 'ដោះស្ទះលូទឹក', 'Kitchen sink, bathroom floor drain or basin.', 'fixed_price', 'fixed', 15, 'USD', 60) ON CONFLICT (id) DO NOTHING;
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000303', 'de300000-0000-4000-8000-000100000003', (SELECT id FROM categories WHERE name_en = 'Plumbing'), 'Toilet repair', 'ជួសជុលបង្គន់', 'Running water, weak flush, leaks or a loose seat. Price after a look.', 'quote_based', 'quote', 15, 'USD', 60) ON CONFLICT (id) DO NOTHING;
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000304', 'de300000-0000-4000-8000-000100000003', (SELECT id FROM categories WHERE name_en = 'Plumbing'), 'Install a water heater', 'តំឡើងម៉ាស៊ីនទឹកក្តៅ', 'Instant or tank heater, water side only.', 'fixed_price', 'fixed', 25, 'USD', 120) ON CONFLICT (id) DO NOTHING;
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000305', 'de300000-0000-4000-8000-000100000003', (SELECT id FROM categories WHERE name_en = 'Plumbing'), 'Water pump repair', 'ជួសជុលម៉ាស៊ីនបូមទឹក', 'Weak pressure or a pump that will not start.', 'quote_based', 'quote', 20, 'USD', 120) ON CONFLICT (id) DO NOTHING;

-- Provider: Bright Spark Electric
INSERT INTO users (id, email, phone, password_hash, display_name, language, phone_verified_at) VALUES ('de300000-0000-4000-8000-000100000004', 'brightspark@camcare.test', '+85510000204', 'pbkdf2-sha512$210000$Y1XaeK6UnAe9WW19AVN4jQ==$q67JX1ybdD8d9cTlXbUyHCKWxu4qFA8OGecJ5C2CJ+k=', 'Bright Spark Electric', 'km', now()) ON CONFLICT (id) DO NOTHING;
INSERT INTO user_roles (user_id, role) VALUES ('de300000-0000-4000-8000-000100000004', 'provider') ON CONFLICT DO NOTHING;
INSERT INTO provider_profiles (user_id, business_name, provider_type, bio, status, verified_at, avg_response_minutes) VALUES ('de300000-0000-4000-8000-000100000004', 'Bright Spark Electric', 'company', 'Licensed electricians for homes and small shops. Safety first, clean finish.', 'verified', now(), 30) ON CONFLICT (user_id) DO NOTHING;
INSERT INTO provider_categories (provider_id, category_id, status) VALUES ('de300000-0000-4000-8000-000100000004', (SELECT id FROM categories WHERE name_en = 'Electrical'), 'approved') ON CONFLICT DO NOTHING;
INSERT INTO provider_verifications (id, provider_id, status, decided_by, decision_note, decided_at) SELECT 'de300000-0000-4000-8000-000900000004', 'de300000-0000-4000-8000-000100000004', 'approved', r.user_id, 'Demo provider', now() FROM user_roles r WHERE r.role = 'admin' LIMIT 1 ON CONFLICT (id) DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000004', 'Daun Penh') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000004', 'Chamkar Mon') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000004', 'Boeng Keng Kang') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000004', 'Toul Kork') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000004', 'Prampir Makara') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000004', 'Sen Sok') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000004', 'Chbar Ampov') ON CONFLICT DO NOTHING;
DELETE FROM working_hours WHERE provider_id = 'de300000-0000-4000-8000-000100000004';
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000004', 1, '08:00', '17:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000004', 2, '08:00', '17:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000004', 3, '08:00', '17:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000004', 4, '08:00', '17:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000004', 5, '08:00', '17:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000004', 6, '08:00', '12:00');
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000401', 'de300000-0000-4000-8000-000100000004', (SELECT id FROM categories WHERE name_en = 'Electrical'), 'Replace a socket or switch', 'ប្តូរព្រីភ្លើង ឬកុងតាក់', 'Price per item, part included.', 'fixed_price', 'fixed', 6, 'USD', 30) ON CONFLICT (id) DO NOTHING;
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000402', 'de300000-0000-4000-8000-000100000004', (SELECT id FROM categories WHERE name_en = 'Electrical'), 'Install lights or a ceiling fan', 'តំឡើងអំពូលភ្លើង ឬកង្ហារពិដាន', 'Up to 2 lights or one ceiling fan.', 'fixed_price', 'fixed', 10, 'USD', 60) ON CONFLICT (id) DO NOTHING;
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000403', 'de300000-0000-4000-8000-000100000004', (SELECT id FROM categories WHERE name_en = 'Electrical'), 'Breaker keeps tripping', 'ពិនិត្យឌីស្យុងទ័រលោតញឹកញាប់', 'We find the fault and send a price before fixing it.', 'quote_based', 'quote', 15, 'USD', 60) ON CONFLICT (id) DO NOTHING;
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000404', 'de300000-0000-4000-8000-000100000004', (SELECT id FROM categories WHERE name_en = 'Electrical'), 'New wiring for one room', 'រៀបចំខ្សែភ្លើងថ្មីក្នុងបន្ទប់', 'Sockets, switches and lights for one room, priced after a look.', 'quote_based', 'quote', 40, 'USD', 240) ON CONFLICT (id) DO NOTHING;

-- Provider: Srey Neang Cleaning
INSERT INTO users (id, email, phone, password_hash, display_name, language, phone_verified_at) VALUES ('de300000-0000-4000-8000-000100000005', 'sreyneang.clean@camcare.test', '+85510000205', 'pbkdf2-sha512$210000$Y1XaeK6UnAe9WW19AVN4jQ==$q67JX1ybdD8d9cTlXbUyHCKWxu4qFA8OGecJ5C2CJ+k=', 'Srey Neang Cleaning', 'km', now()) ON CONFLICT (id) DO NOTHING;
INSERT INTO user_roles (user_id, role) VALUES ('de300000-0000-4000-8000-000100000005', 'provider') ON CONFLICT DO NOTHING;
INSERT INTO provider_profiles (user_id, business_name, provider_type, bio, status, verified_at, avg_response_minutes) VALUES ('de300000-0000-4000-8000-000100000005', 'Srey Neang Cleaning', 'individual', 'Team of two. Careful, quiet and on time. We bring our own supplies.', 'verified', now(), 10) ON CONFLICT (user_id) DO NOTHING;
INSERT INTO provider_categories (provider_id, category_id, status) VALUES ('de300000-0000-4000-8000-000100000005', (SELECT id FROM categories WHERE name_en = 'Home cleaning'), 'approved') ON CONFLICT DO NOTHING;
INSERT INTO provider_verifications (id, provider_id, status, decided_by, decision_note, decided_at) SELECT 'de300000-0000-4000-8000-000900000005', 'de300000-0000-4000-8000-000100000005', 'approved', r.user_id, 'Demo provider', now() FROM user_roles r WHERE r.role = 'admin' LIMIT 1 ON CONFLICT (id) DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000005', 'Boeng Keng Kang') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000005', 'Chamkar Mon') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000005', 'Toul Kork') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000005', 'Daun Penh') ON CONFLICT DO NOTHING;
DELETE FROM working_hours WHERE provider_id = 'de300000-0000-4000-8000-000100000005';
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000005', 0, '07:00', '19:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000005', 1, '07:00', '19:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000005', 2, '07:00', '19:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000005', 3, '07:00', '19:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000005', 4, '07:00', '19:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000005', 5, '07:00', '19:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000005', 6, '07:00', '19:00');
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000501', 'de300000-0000-4000-8000-000100000005', (SELECT id FROM categories WHERE name_en = 'Home cleaning'), 'Studio or 1-bedroom clean', 'សម្អាតបន្ទប់ស្ទូឌីយ៉ូ ឬ ១ បន្ទប់គេង', 'Floors, bathroom, kitchen surfaces and dusting.', 'fixed_price', 'fixed', 20, 'USD', 120) ON CONFLICT (id) DO NOTHING;
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000502', 'de300000-0000-4000-8000-000100000005', (SELECT id FROM categories WHERE name_en = 'Home cleaning'), '2–3 bedroom house clean', 'សម្អាតផ្ទះ ២-៣ បន្ទប់គេង', 'Whole house, two cleaners.', 'fixed_price', 'fixed', 35, 'USD', 240) ON CONFLICT (id) DO NOTHING;
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000503', 'de300000-0000-4000-8000-000100000005', (SELECT id FROM categories WHERE name_en = 'Home cleaning'), 'Kitchen deep clean', 'សម្អាតផ្ទះបាយឲ្យស្អាតល្អ', 'Grease on the hood, stove, tiles and cupboards.', 'fixed_price', 'fixed', 30, 'USD', 180) ON CONFLICT (id) DO NOTHING;

-- Provider: CleanHome PP
INSERT INTO users (id, email, phone, password_hash, display_name, language, phone_verified_at) VALUES ('de300000-0000-4000-8000-000100000006', 'cleanhome.pp@camcare.test', '+85510000206', 'pbkdf2-sha512$210000$Y1XaeK6UnAe9WW19AVN4jQ==$q67JX1ybdD8d9cTlXbUyHCKWxu4qFA8OGecJ5C2CJ+k=', 'CleanHome PP', 'km', now()) ON CONFLICT (id) DO NOTHING;
INSERT INTO user_roles (user_id, role) VALUES ('de300000-0000-4000-8000-000100000006', 'provider') ON CONFLICT DO NOTHING;
INSERT INTO provider_profiles (user_id, business_name, provider_type, bio, status, verified_at, avg_response_minutes) VALUES ('de300000-0000-4000-8000-000100000006', 'CleanHome PP', 'company', 'Deep cleaning and fabric care with professional machines.', 'verified', now(), 35) ON CONFLICT (user_id) DO NOTHING;
INSERT INTO provider_categories (provider_id, category_id, status) VALUES ('de300000-0000-4000-8000-000100000006', (SELECT id FROM categories WHERE name_en = 'Home cleaning'), 'approved') ON CONFLICT DO NOTHING;
INSERT INTO provider_verifications (id, provider_id, status, decided_by, decision_note, decided_at) SELECT 'de300000-0000-4000-8000-000900000006', 'de300000-0000-4000-8000-000100000006', 'approved', r.user_id, 'Demo provider', now() FROM user_roles r WHERE r.role = 'admin' LIMIT 1 ON CONFLICT (id) DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000006', 'Sen Sok') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000006', 'Russey Keo') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000006', 'Chbar Ampov') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000006', 'Mean Chey') ON CONFLICT DO NOTHING;
INSERT INTO service_areas (provider_id, district) VALUES ('de300000-0000-4000-8000-000100000006', 'Toul Kork') ON CONFLICT DO NOTHING;
DELETE FROM working_hours WHERE provider_id = 'de300000-0000-4000-8000-000100000006';
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000006', 0, '08:00', '18:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000006', 2, '08:00', '18:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000006', 3, '08:00', '18:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000006', 4, '08:00', '18:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000006', 5, '08:00', '18:00');
INSERT INTO working_hours (provider_id, weekday, start_time, end_time) VALUES ('de300000-0000-4000-8000-000100000006', 6, '08:00', '18:00');
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000601', 'de300000-0000-4000-8000-000100000006', (SELECT id FROM categories WHERE name_en = 'Home cleaning'), 'Deep clean after moving', 'សម្អាតធំពេលផ្លាស់ផ្ទះ', 'Empty house or apartment, inside cupboards and windows.', 'fixed_price', 'fixed', 60, 'USD', 360) ON CONFLICT (id) DO NOTHING;
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000602', 'de300000-0000-4000-8000-000100000006', (SELECT id FROM categories WHERE name_en = 'Home cleaning'), 'Sofa cleaning', 'សម្អាតសាឡុង', 'Up to a 3-seat fabric sofa, machine wash and dry.', 'fixed_price', 'fixed', 25, 'USD', 120) ON CONFLICT (id) DO NOTHING;
INSERT INTO services (id, provider_id, category_id, title_en, title_km, description, booking_type, price_model, base_price, currency, duration_minutes) VALUES ('de300000-0000-4000-8000-000200000603', 'de300000-0000-4000-8000-000100000006', (SELECT id FROM categories WHERE name_en = 'Home cleaning'), 'Mattress cleaning', 'សម្អាតពូក', 'One mattress, dust-mite treatment included.', 'fixed_price', 'fixed', 15, 'USD', 60) ON CONFLICT (id) DO NOTHING;

-- Customer: Sophea (demo)
INSERT INTO users (id, email, phone, password_hash, display_name, language, phone_verified_at) VALUES ('de300000-0000-4000-8000-000300000001', 'customer.a@camcare.test', '+85510000301', 'pbkdf2-sha512$210000$Y1XaeK6UnAe9WW19AVN4jQ==$q67JX1ybdD8d9cTlXbUyHCKWxu4qFA8OGecJ5C2CJ+k=', 'Sophea (demo)', 'en', now()) ON CONFLICT (id) DO NOTHING;
INSERT INTO user_roles (user_id, role) VALUES ('de300000-0000-4000-8000-000300000001', 'customer') ON CONFLICT DO NOTHING;
INSERT INTO addresses (id, customer_id, label, line, district) VALUES ('de300000-0000-4000-8000-000400000001', 'de300000-0000-4000-8000-000300000001', 'Home', 'Street 278, house 12', 'Boeng Keng Kang') ON CONFLICT (id) DO NOTHING;
UPDATE customer_profiles SET default_address_id = 'de300000-0000-4000-8000-000400000001' WHERE user_id = 'de300000-0000-4000-8000-000300000001' AND default_address_id IS NULL;

-- Customer: Rithy (demo)
INSERT INTO users (id, email, phone, password_hash, display_name, language, phone_verified_at) VALUES ('de300000-0000-4000-8000-000300000002', 'customer.b@camcare.test', '+85510000302', 'pbkdf2-sha512$210000$Y1XaeK6UnAe9WW19AVN4jQ==$q67JX1ybdD8d9cTlXbUyHCKWxu4qFA8OGecJ5C2CJ+k=', 'Rithy (demo)', 'en', now()) ON CONFLICT (id) DO NOTHING;
INSERT INTO user_roles (user_id, role) VALUES ('de300000-0000-4000-8000-000300000002', 'customer') ON CONFLICT DO NOTHING;
INSERT INTO addresses (id, customer_id, label, line, district) VALUES ('de300000-0000-4000-8000-000400000002', 'de300000-0000-4000-8000-000300000002', 'Home', 'Street 1986, Borey Peng Huoth', 'Sen Sok') ON CONFLICT (id) DO NOTHING;
UPDATE customer_profiles SET default_address_id = 'de300000-0000-4000-8000-000400000002' WHERE user_id = 'de300000-0000-4000-8000-000300000002' AND default_address_id IS NULL;

-- Customer: Malis (demo)
INSERT INTO users (id, email, phone, password_hash, display_name, language, phone_verified_at) VALUES ('de300000-0000-4000-8000-000300000003', 'customer.c@camcare.test', '+85510000303', 'pbkdf2-sha512$210000$Y1XaeK6UnAe9WW19AVN4jQ==$q67JX1ybdD8d9cTlXbUyHCKWxu4qFA8OGecJ5C2CJ+k=', 'Malis (demo)', 'en', now()) ON CONFLICT (id) DO NOTHING;
INSERT INTO user_roles (user_id, role) VALUES ('de300000-0000-4000-8000-000300000003', 'customer') ON CONFLICT DO NOTHING;
INSERT INTO addresses (id, customer_id, label, line, district) VALUES ('de300000-0000-4000-8000-000400000003', 'de300000-0000-4000-8000-000300000003', 'Apartment', 'Street 516, building B, room 405', 'Toul Kork') ON CONFLICT (id) DO NOTHING;
UPDATE customer_profiles SET default_address_id = 'de300000-0000-4000-8000-000400000003' WHERE user_id = 'de300000-0000-4000-8000-000300000003' AND default_address_id IS NULL;

-- Version 1 of this script added finished jobs without payments. Remove those so they can be redone properly.
-- (Needs the postgres superuser, which 'docker compose exec ... -U postgres' is.)
SET LOCAL session_replication_role = replica;
DELETE FROM reviews WHERE id::text LIKE 'de300000-0000-4000-8000-0006%' AND booking_id IN (SELECT b.id FROM bookings b WHERE b.id::text LIKE 'de300000-0000-4000-8000-0005%' AND NOT EXISTS (SELECT 1 FROM payments p WHERE p.booking_id = b.id));
DELETE FROM booking_status_history WHERE booking_id IN (SELECT b.id FROM bookings b WHERE b.id::text LIKE 'de300000-0000-4000-8000-0005%' AND NOT EXISTS (SELECT 1 FROM payments p WHERE p.booking_id = b.id));
DELETE FROM bookings b WHERE b.id::text LIKE 'de300000-0000-4000-8000-0005%' AND NOT EXISTS (SELECT 1 FROM payments p WHERE p.booking_id = b.id);
SET LOCAL session_replication_role = origin;

-- Finished, paid jobs with reviews. Each goes through the real steps: waiting for payment, paid (with the
-- 12% commission split in the ledger), in progress, done, reviewed. So dashboards, earnings and ratings all match.
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM bookings WHERE id = 'de300000-0000-4000-8000-000500000001') THEN
    INSERT INTO bookings (id, customer_id, provider_id, service_id, address_id, address_line, address_district, booking_type, status,
      problem_description, scheduled_start, scheduled_end, subtotal, commission_rate, commission_amount, total, currency, created_at)
    VALUES ('de300000-0000-4000-8000-000500000001', 'de300000-0000-4000-8000-000300000002', 'de300000-0000-4000-8000-000100000001', 'de300000-0000-4000-8000-000200000101', 'de300000-0000-4000-8000-000400000002', 'Street 1986, Borey Peng Huoth', 'Sen Sok', 'fixed_price', 'payment_pending',
      'Demo job', date_trunc('day', now()) - interval '1 days' + interval '2 hours', date_trunc('day', now()) - interval '1 days' + interval '2 hours' + interval '60 minutes', 12, 12.00, 1.44, 12, 'USD', date_trunc('day', now()) - interval '1 days' + interval '2 hours' - interval '1 day');
    INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, currency, qr_payload, qr_md5, expires_at, created_at)
    VALUES ('de300000-0000-4000-8000-000700000001', 'de300000-0000-4000-8000-000500000001', 'bakong', 'khqr:' || md5('de300000-0000-4000-8000-000700000001'), 'khqr', 12, 'USD', 'demo', md5('de300000-0000-4000-8000-000700000001'), date_trunc('day', now()) - interval '1 days' + interval '2 hours' - interval '23 hours', date_trunc('day', now()) - interval '1 days' + interval '2 hours' - interval '1 day');
    UPDATE payments SET status = 'succeeded', gateway_ref = 'demo-0001', paid_at = date_trunc('day', now()) - interval '1 days' + interval '2 hours' - interval '1 day' + interval '3 minutes' WHERE id = 'de300000-0000-4000-8000-000700000001';
    INSERT INTO ledger_entries (account_type, account_id, booking_id, payment_id, entry_type, direction, amount, currency, created_at) VALUES
      ('gateway', NULL, 'de300000-0000-4000-8000-000500000001', 'de300000-0000-4000-8000-000700000001', 'customer_payment', 'debit', 12, 'USD', date_trunc('day', now()) - interval '1 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('provider', 'de300000-0000-4000-8000-000100000001', 'de300000-0000-4000-8000-000500000001', 'de300000-0000-4000-8000-000700000001', 'provider_earning', 'credit', 10.56, 'USD', date_trunc('day', now()) - interval '1 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('platform', NULL, 'de300000-0000-4000-8000-000500000001', 'de300000-0000-4000-8000-000700000001', 'platform_commission', 'credit', 1.44, 'USD', date_trunc('day', now()) - interval '1 days' + interval '2 hours' - interval '1 day' + interval '3 minutes');
    UPDATE bookings SET status = 'paid' WHERE id = 'de300000-0000-4000-8000-000500000001';
    UPDATE bookings SET status = 'in_progress' WHERE id = 'de300000-0000-4000-8000-000500000001';
    UPDATE bookings SET status = 'awaiting_confirmation' WHERE id = 'de300000-0000-4000-8000-000500000001';
    UPDATE bookings SET status = 'completed' WHERE id = 'de300000-0000-4000-8000-000500000001';
  END IF;
END $$;
INSERT INTO reviews (id, booking_id, customer_id, provider_id, rating, comment, created_at) VALUES ('de300000-0000-4000-8000-000600000001', 'de300000-0000-4000-8000-000500000001', 'de300000-0000-4000-8000-000300000002', 'de300000-0000-4000-8000-000100000001', 5, 'Good work and fair price. Will book again.', date_trunc('day', now()) - interval '1 days' + interval '2 hours' + interval '1 day') ON CONFLICT (id) DO NOTHING;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM bookings WHERE id = 'de300000-0000-4000-8000-000500000002') THEN
    INSERT INTO bookings (id, customer_id, provider_id, service_id, address_id, address_line, address_district, booking_type, status,
      problem_description, scheduled_start, scheduled_end, subtotal, commission_rate, commission_amount, total, currency, created_at)
    VALUES ('de300000-0000-4000-8000-000500000002', 'de300000-0000-4000-8000-000300000003', 'de300000-0000-4000-8000-000100000001', 'de300000-0000-4000-8000-000200000102', 'de300000-0000-4000-8000-000400000003', 'Street 516, building B, room 405', 'Toul Kork', 'fixed_price', 'payment_pending',
      'Demo job', date_trunc('day', now()) - interval '2 days' + interval '2 hours', date_trunc('day', now()) - interval '2 days' + interval '2 hours' + interval '60 minutes', 20, 12.00, 2.4, 20, 'USD', date_trunc('day', now()) - interval '2 days' + interval '2 hours' - interval '1 day');
    INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, currency, qr_payload, qr_md5, expires_at, created_at)
    VALUES ('de300000-0000-4000-8000-000700000002', 'de300000-0000-4000-8000-000500000002', 'bakong', 'khqr:' || md5('de300000-0000-4000-8000-000700000002'), 'khqr', 20, 'USD', 'demo', md5('de300000-0000-4000-8000-000700000002'), date_trunc('day', now()) - interval '2 days' + interval '2 hours' - interval '23 hours', date_trunc('day', now()) - interval '2 days' + interval '2 hours' - interval '1 day');
    UPDATE payments SET status = 'succeeded', gateway_ref = 'demo-0002', paid_at = date_trunc('day', now()) - interval '2 days' + interval '2 hours' - interval '1 day' + interval '3 minutes' WHERE id = 'de300000-0000-4000-8000-000700000002';
    INSERT INTO ledger_entries (account_type, account_id, booking_id, payment_id, entry_type, direction, amount, currency, created_at) VALUES
      ('gateway', NULL, 'de300000-0000-4000-8000-000500000002', 'de300000-0000-4000-8000-000700000002', 'customer_payment', 'debit', 20, 'USD', date_trunc('day', now()) - interval '2 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('provider', 'de300000-0000-4000-8000-000100000001', 'de300000-0000-4000-8000-000500000002', 'de300000-0000-4000-8000-000700000002', 'provider_earning', 'credit', 17.6, 'USD', date_trunc('day', now()) - interval '2 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('platform', NULL, 'de300000-0000-4000-8000-000500000002', 'de300000-0000-4000-8000-000700000002', 'platform_commission', 'credit', 2.4, 'USD', date_trunc('day', now()) - interval '2 days' + interval '2 hours' - interval '1 day' + interval '3 minutes');
    UPDATE bookings SET status = 'paid' WHERE id = 'de300000-0000-4000-8000-000500000002';
    UPDATE bookings SET status = 'in_progress' WHERE id = 'de300000-0000-4000-8000-000500000002';
    UPDATE bookings SET status = 'awaiting_confirmation' WHERE id = 'de300000-0000-4000-8000-000500000002';
    UPDATE bookings SET status = 'completed' WHERE id = 'de300000-0000-4000-8000-000500000002';
  END IF;
END $$;
INSERT INTO reviews (id, booking_id, customer_id, provider_id, rating, comment, created_at) VALUES ('de300000-0000-4000-8000-000600000002', 'de300000-0000-4000-8000-000500000002', 'de300000-0000-4000-8000-000300000003', 'de300000-0000-4000-8000-000100000001', 4, 'Explained the problem clearly before starting.', date_trunc('day', now()) - interval '2 days' + interval '2 hours' + interval '1 day') ON CONFLICT (id) DO NOTHING;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM bookings WHERE id = 'de300000-0000-4000-8000-000500000003') THEN
    INSERT INTO bookings (id, customer_id, provider_id, service_id, address_id, address_line, address_district, booking_type, status,
      problem_description, scheduled_start, scheduled_end, subtotal, commission_rate, commission_amount, total, currency, created_at)
    VALUES ('de300000-0000-4000-8000-000500000003', 'de300000-0000-4000-8000-000300000001', 'de300000-0000-4000-8000-000100000001', 'de300000-0000-4000-8000-000200000103', 'de300000-0000-4000-8000-000400000001', 'Street 278, house 12', 'Boeng Keng Kang', 'quote_based', 'payment_pending',
      'Demo job', date_trunc('day', now()) - interval '3 days' + interval '2 hours', date_trunc('day', now()) - interval '3 days' + interval '2 hours' + interval '45 minutes', 33, 12.00, 3.96, 33, 'USD', date_trunc('day', now()) - interval '3 days' + interval '2 hours' - interval '1 day');
    INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, currency, qr_payload, qr_md5, expires_at, created_at)
    VALUES ('de300000-0000-4000-8000-000700000003', 'de300000-0000-4000-8000-000500000003', 'bakong', 'khqr:' || md5('de300000-0000-4000-8000-000700000003'), 'khqr', 33, 'USD', 'demo', md5('de300000-0000-4000-8000-000700000003'), date_trunc('day', now()) - interval '3 days' + interval '2 hours' - interval '23 hours', date_trunc('day', now()) - interval '3 days' + interval '2 hours' - interval '1 day');
    UPDATE payments SET status = 'succeeded', gateway_ref = 'demo-0003', paid_at = date_trunc('day', now()) - interval '3 days' + interval '2 hours' - interval '1 day' + interval '3 minutes' WHERE id = 'de300000-0000-4000-8000-000700000003';
    INSERT INTO ledger_entries (account_type, account_id, booking_id, payment_id, entry_type, direction, amount, currency, created_at) VALUES
      ('gateway', NULL, 'de300000-0000-4000-8000-000500000003', 'de300000-0000-4000-8000-000700000003', 'customer_payment', 'debit', 33, 'USD', date_trunc('day', now()) - interval '3 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('provider', 'de300000-0000-4000-8000-000100000001', 'de300000-0000-4000-8000-000500000003', 'de300000-0000-4000-8000-000700000003', 'provider_earning', 'credit', 29.04, 'USD', date_trunc('day', now()) - interval '3 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('platform', NULL, 'de300000-0000-4000-8000-000500000003', 'de300000-0000-4000-8000-000700000003', 'platform_commission', 'credit', 3.96, 'USD', date_trunc('day', now()) - interval '3 days' + interval '2 hours' - interval '1 day' + interval '3 minutes');
    UPDATE bookings SET status = 'paid' WHERE id = 'de300000-0000-4000-8000-000500000003';
    UPDATE bookings SET status = 'in_progress' WHERE id = 'de300000-0000-4000-8000-000500000003';
    UPDATE bookings SET status = 'awaiting_confirmation' WHERE id = 'de300000-0000-4000-8000-000500000003';
    UPDATE bookings SET status = 'completed' WHERE id = 'de300000-0000-4000-8000-000500000003';
  END IF;
END $$;
INSERT INTO reviews (id, booking_id, customer_id, provider_id, rating, comment, created_at) VALUES ('de300000-0000-4000-8000-000600000003', 'de300000-0000-4000-8000-000500000003', 'de300000-0000-4000-8000-000300000001', 'de300000-0000-4000-8000-000100000001', 5, 'Clean work, no mess left behind.', date_trunc('day', now()) - interval '3 days' + interval '2 hours' + interval '1 day') ON CONFLICT (id) DO NOTHING;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM bookings WHERE id = 'de300000-0000-4000-8000-000500000004') THEN
    INSERT INTO bookings (id, customer_id, provider_id, service_id, address_id, address_line, address_district, booking_type, status,
      problem_description, scheduled_start, scheduled_end, subtotal, commission_rate, commission_amount, total, currency, created_at)
    VALUES ('de300000-0000-4000-8000-000500000004', 'de300000-0000-4000-8000-000300000002', 'de300000-0000-4000-8000-000100000002', 'de300000-0000-4000-8000-000200000201', 'de300000-0000-4000-8000-000400000002', 'Street 1986, Borey Peng Huoth', 'Sen Sok', 'fixed_price', 'payment_pending',
      'Demo job', date_trunc('day', now()) - interval '4 days' + interval '2 hours', date_trunc('day', now()) - interval '4 days' + interval '2 hours' + interval '60 minutes', 10, 12.00, 1.2, 10, 'USD', date_trunc('day', now()) - interval '4 days' + interval '2 hours' - interval '1 day');
    INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, currency, qr_payload, qr_md5, expires_at, created_at)
    VALUES ('de300000-0000-4000-8000-000700000004', 'de300000-0000-4000-8000-000500000004', 'bakong', 'khqr:' || md5('de300000-0000-4000-8000-000700000004'), 'khqr', 10, 'USD', 'demo', md5('de300000-0000-4000-8000-000700000004'), date_trunc('day', now()) - interval '4 days' + interval '2 hours' - interval '23 hours', date_trunc('day', now()) - interval '4 days' + interval '2 hours' - interval '1 day');
    UPDATE payments SET status = 'succeeded', gateway_ref = 'demo-0004', paid_at = date_trunc('day', now()) - interval '4 days' + interval '2 hours' - interval '1 day' + interval '3 minutes' WHERE id = 'de300000-0000-4000-8000-000700000004';
    INSERT INTO ledger_entries (account_type, account_id, booking_id, payment_id, entry_type, direction, amount, currency, created_at) VALUES
      ('gateway', NULL, 'de300000-0000-4000-8000-000500000004', 'de300000-0000-4000-8000-000700000004', 'customer_payment', 'debit', 10, 'USD', date_trunc('day', now()) - interval '4 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('provider', 'de300000-0000-4000-8000-000100000002', 'de300000-0000-4000-8000-000500000004', 'de300000-0000-4000-8000-000700000004', 'provider_earning', 'credit', 8.8, 'USD', date_trunc('day', now()) - interval '4 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('platform', NULL, 'de300000-0000-4000-8000-000500000004', 'de300000-0000-4000-8000-000700000004', 'platform_commission', 'credit', 1.2, 'USD', date_trunc('day', now()) - interval '4 days' + interval '2 hours' - interval '1 day' + interval '3 minutes');
    UPDATE bookings SET status = 'paid' WHERE id = 'de300000-0000-4000-8000-000500000004';
    UPDATE bookings SET status = 'in_progress' WHERE id = 'de300000-0000-4000-8000-000500000004';
    UPDATE bookings SET status = 'awaiting_confirmation' WHERE id = 'de300000-0000-4000-8000-000500000004';
    UPDATE bookings SET status = 'completed' WHERE id = 'de300000-0000-4000-8000-000500000004';
  END IF;
END $$;
INSERT INTO reviews (id, booking_id, customer_id, provider_id, rating, comment, created_at) VALUES ('de300000-0000-4000-8000-000600000004', 'de300000-0000-4000-8000-000500000004', 'de300000-0000-4000-8000-000300000002', 'de300000-0000-4000-8000-000100000002', 4, 'A bit late, but the job was done well.', date_trunc('day', now()) - interval '4 days' + interval '2 hours' + interval '1 day') ON CONFLICT (id) DO NOTHING;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM bookings WHERE id = 'de300000-0000-4000-8000-000500000005') THEN
    INSERT INTO bookings (id, customer_id, provider_id, service_id, address_id, address_line, address_district, booking_type, status,
      problem_description, scheduled_start, scheduled_end, subtotal, commission_rate, commission_amount, total, currency, created_at)
    VALUES ('de300000-0000-4000-8000-000500000005', 'de300000-0000-4000-8000-000300000003', 'de300000-0000-4000-8000-000100000002', 'de300000-0000-4000-8000-000200000202', 'de300000-0000-4000-8000-000400000003', 'Street 516, building B, room 405', 'Toul Kork', 'fixed_price', 'payment_pending',
      'Demo job', date_trunc('day', now()) - interval '5 days' + interval '2 hours', date_trunc('day', now()) - interval '5 days' + interval '2 hours' + interval '60 minutes', 18, 12.00, 2.16, 18, 'USD', date_trunc('day', now()) - interval '5 days' + interval '2 hours' - interval '1 day');
    INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, currency, qr_payload, qr_md5, expires_at, created_at)
    VALUES ('de300000-0000-4000-8000-000700000005', 'de300000-0000-4000-8000-000500000005', 'bakong', 'khqr:' || md5('de300000-0000-4000-8000-000700000005'), 'khqr', 18, 'USD', 'demo', md5('de300000-0000-4000-8000-000700000005'), date_trunc('day', now()) - interval '5 days' + interval '2 hours' - interval '23 hours', date_trunc('day', now()) - interval '5 days' + interval '2 hours' - interval '1 day');
    UPDATE payments SET status = 'succeeded', gateway_ref = 'demo-0005', paid_at = date_trunc('day', now()) - interval '5 days' + interval '2 hours' - interval '1 day' + interval '3 minutes' WHERE id = 'de300000-0000-4000-8000-000700000005';
    INSERT INTO ledger_entries (account_type, account_id, booking_id, payment_id, entry_type, direction, amount, currency, created_at) VALUES
      ('gateway', NULL, 'de300000-0000-4000-8000-000500000005', 'de300000-0000-4000-8000-000700000005', 'customer_payment', 'debit', 18, 'USD', date_trunc('day', now()) - interval '5 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('provider', 'de300000-0000-4000-8000-000100000002', 'de300000-0000-4000-8000-000500000005', 'de300000-0000-4000-8000-000700000005', 'provider_earning', 'credit', 15.84, 'USD', date_trunc('day', now()) - interval '5 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('platform', NULL, 'de300000-0000-4000-8000-000500000005', 'de300000-0000-4000-8000-000700000005', 'platform_commission', 'credit', 2.16, 'USD', date_trunc('day', now()) - interval '5 days' + interval '2 hours' - interval '1 day' + interval '3 minutes');
    UPDATE bookings SET status = 'paid' WHERE id = 'de300000-0000-4000-8000-000500000005';
    UPDATE bookings SET status = 'in_progress' WHERE id = 'de300000-0000-4000-8000-000500000005';
    UPDATE bookings SET status = 'awaiting_confirmation' WHERE id = 'de300000-0000-4000-8000-000500000005';
    UPDATE bookings SET status = 'completed' WHERE id = 'de300000-0000-4000-8000-000500000005';
  END IF;
END $$;
INSERT INTO reviews (id, booking_id, customer_id, provider_id, rating, comment, created_at) VALUES ('de300000-0000-4000-8000-000600000005', 'de300000-0000-4000-8000-000500000005', 'de300000-0000-4000-8000-000300000003', 'de300000-0000-4000-8000-000100000002', 5, 'Excellent, highly recommend!', date_trunc('day', now()) - interval '5 days' + interval '2 hours' + interval '1 day') ON CONFLICT (id) DO NOTHING;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM bookings WHERE id = 'de300000-0000-4000-8000-000500000006') THEN
    INSERT INTO bookings (id, customer_id, provider_id, service_id, address_id, address_line, address_district, booking_type, status,
      problem_description, scheduled_start, scheduled_end, subtotal, commission_rate, commission_amount, total, currency, created_at)
    VALUES ('de300000-0000-4000-8000-000500000006', 'de300000-0000-4000-8000-000300000001', 'de300000-0000-4000-8000-000100000003', 'de300000-0000-4000-8000-000200000301', 'de300000-0000-4000-8000-000400000001', 'Street 278, house 12', 'Boeng Keng Kang', 'fixed_price', 'payment_pending',
      'Demo job', date_trunc('day', now()) - interval '6 days' + interval '2 hours', date_trunc('day', now()) - interval '6 days' + interval '2 hours' + interval '60 minutes', 10, 12.00, 1.2, 10, 'USD', date_trunc('day', now()) - interval '6 days' + interval '2 hours' - interval '1 day');
    INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, currency, qr_payload, qr_md5, expires_at, created_at)
    VALUES ('de300000-0000-4000-8000-000700000006', 'de300000-0000-4000-8000-000500000006', 'bakong', 'khqr:' || md5('de300000-0000-4000-8000-000700000006'), 'khqr', 10, 'USD', 'demo', md5('de300000-0000-4000-8000-000700000006'), date_trunc('day', now()) - interval '6 days' + interval '2 hours' - interval '23 hours', date_trunc('day', now()) - interval '6 days' + interval '2 hours' - interval '1 day');
    UPDATE payments SET status = 'succeeded', gateway_ref = 'demo-0006', paid_at = date_trunc('day', now()) - interval '6 days' + interval '2 hours' - interval '1 day' + interval '3 minutes' WHERE id = 'de300000-0000-4000-8000-000700000006';
    INSERT INTO ledger_entries (account_type, account_id, booking_id, payment_id, entry_type, direction, amount, currency, created_at) VALUES
      ('gateway', NULL, 'de300000-0000-4000-8000-000500000006', 'de300000-0000-4000-8000-000700000006', 'customer_payment', 'debit', 10, 'USD', date_trunc('day', now()) - interval '6 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('provider', 'de300000-0000-4000-8000-000100000003', 'de300000-0000-4000-8000-000500000006', 'de300000-0000-4000-8000-000700000006', 'provider_earning', 'credit', 8.8, 'USD', date_trunc('day', now()) - interval '6 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('platform', NULL, 'de300000-0000-4000-8000-000500000006', 'de300000-0000-4000-8000-000700000006', 'platform_commission', 'credit', 1.2, 'USD', date_trunc('day', now()) - interval '6 days' + interval '2 hours' - interval '1 day' + interval '3 minutes');
    UPDATE bookings SET status = 'paid' WHERE id = 'de300000-0000-4000-8000-000500000006';
    UPDATE bookings SET status = 'in_progress' WHERE id = 'de300000-0000-4000-8000-000500000006';
    UPDATE bookings SET status = 'awaiting_confirmation' WHERE id = 'de300000-0000-4000-8000-000500000006';
    UPDATE bookings SET status = 'completed' WHERE id = 'de300000-0000-4000-8000-000500000006';
  END IF;
END $$;
INSERT INTO reviews (id, booking_id, customer_id, provider_id, rating, comment, created_at) VALUES ('de300000-0000-4000-8000-000600000006', 'de300000-0000-4000-8000-000500000006', 'de300000-0000-4000-8000-000300000001', 'de300000-0000-4000-8000-000100000003', 5, 'Friendly and professional.', date_trunc('day', now()) - interval '6 days' + interval '2 hours' + interval '1 day') ON CONFLICT (id) DO NOTHING;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM bookings WHERE id = 'de300000-0000-4000-8000-000500000007') THEN
    INSERT INTO bookings (id, customer_id, provider_id, service_id, address_id, address_line, address_district, booking_type, status,
      problem_description, scheduled_start, scheduled_end, subtotal, commission_rate, commission_amount, total, currency, created_at)
    VALUES ('de300000-0000-4000-8000-000500000007', 'de300000-0000-4000-8000-000300000002', 'de300000-0000-4000-8000-000100000003', 'de300000-0000-4000-8000-000200000302', 'de300000-0000-4000-8000-000400000002', 'Street 1986, Borey Peng Huoth', 'Sen Sok', 'fixed_price', 'payment_pending',
      'Demo job', date_trunc('day', now()) - interval '7 days' + interval '2 hours', date_trunc('day', now()) - interval '7 days' + interval '2 hours' + interval '60 minutes', 15, 12.00, 1.8, 15, 'USD', date_trunc('day', now()) - interval '7 days' + interval '2 hours' - interval '1 day');
    INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, currency, qr_payload, qr_md5, expires_at, created_at)
    VALUES ('de300000-0000-4000-8000-000700000007', 'de300000-0000-4000-8000-000500000007', 'bakong', 'khqr:' || md5('de300000-0000-4000-8000-000700000007'), 'khqr', 15, 'USD', 'demo', md5('de300000-0000-4000-8000-000700000007'), date_trunc('day', now()) - interval '7 days' + interval '2 hours' - interval '23 hours', date_trunc('day', now()) - interval '7 days' + interval '2 hours' - interval '1 day');
    UPDATE payments SET status = 'succeeded', gateway_ref = 'demo-0007', paid_at = date_trunc('day', now()) - interval '7 days' + interval '2 hours' - interval '1 day' + interval '3 minutes' WHERE id = 'de300000-0000-4000-8000-000700000007';
    INSERT INTO ledger_entries (account_type, account_id, booking_id, payment_id, entry_type, direction, amount, currency, created_at) VALUES
      ('gateway', NULL, 'de300000-0000-4000-8000-000500000007', 'de300000-0000-4000-8000-000700000007', 'customer_payment', 'debit', 15, 'USD', date_trunc('day', now()) - interval '7 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('provider', 'de300000-0000-4000-8000-000100000003', 'de300000-0000-4000-8000-000500000007', 'de300000-0000-4000-8000-000700000007', 'provider_earning', 'credit', 13.2, 'USD', date_trunc('day', now()) - interval '7 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('platform', NULL, 'de300000-0000-4000-8000-000500000007', 'de300000-0000-4000-8000-000700000007', 'platform_commission', 'credit', 1.8, 'USD', date_trunc('day', now()) - interval '7 days' + interval '2 hours' - interval '1 day' + interval '3 minutes');
    UPDATE bookings SET status = 'paid' WHERE id = 'de300000-0000-4000-8000-000500000007';
    UPDATE bookings SET status = 'in_progress' WHERE id = 'de300000-0000-4000-8000-000500000007';
    UPDATE bookings SET status = 'awaiting_confirmation' WHERE id = 'de300000-0000-4000-8000-000500000007';
    UPDATE bookings SET status = 'completed' WHERE id = 'de300000-0000-4000-8000-000500000007';
  END IF;
END $$;
INSERT INTO reviews (id, booking_id, customer_id, provider_id, rating, comment, created_at) VALUES ('de300000-0000-4000-8000-000600000007', 'de300000-0000-4000-8000-000500000007', 'de300000-0000-4000-8000-000300000002', 'de300000-0000-4000-8000-000100000003', 5, 'Came on time and fixed it fast. Very polite.', date_trunc('day', now()) - interval '7 days' + interval '2 hours' + interval '1 day') ON CONFLICT (id) DO NOTHING;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM bookings WHERE id = 'de300000-0000-4000-8000-000500000008') THEN
    INSERT INTO bookings (id, customer_id, provider_id, service_id, address_id, address_line, address_district, booking_type, status,
      problem_description, scheduled_start, scheduled_end, subtotal, commission_rate, commission_amount, total, currency, created_at)
    VALUES ('de300000-0000-4000-8000-000500000008', 'de300000-0000-4000-8000-000300000003', 'de300000-0000-4000-8000-000100000003', 'de300000-0000-4000-8000-000200000303', 'de300000-0000-4000-8000-000400000003', 'Street 516, building B, room 405', 'Toul Kork', 'quote_based', 'payment_pending',
      'Demo job', date_trunc('day', now()) - interval '8 days' + interval '2 hours', date_trunc('day', now()) - interval '8 days' + interval '2 hours' + interval '60 minutes', 40, 12.00, 4.8, 40, 'USD', date_trunc('day', now()) - interval '8 days' + interval '2 hours' - interval '1 day');
    INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, currency, qr_payload, qr_md5, expires_at, created_at)
    VALUES ('de300000-0000-4000-8000-000700000008', 'de300000-0000-4000-8000-000500000008', 'bakong', 'khqr:' || md5('de300000-0000-4000-8000-000700000008'), 'khqr', 40, 'USD', 'demo', md5('de300000-0000-4000-8000-000700000008'), date_trunc('day', now()) - interval '8 days' + interval '2 hours' - interval '23 hours', date_trunc('day', now()) - interval '8 days' + interval '2 hours' - interval '1 day');
    UPDATE payments SET status = 'succeeded', gateway_ref = 'demo-0008', paid_at = date_trunc('day', now()) - interval '8 days' + interval '2 hours' - interval '1 day' + interval '3 minutes' WHERE id = 'de300000-0000-4000-8000-000700000008';
    INSERT INTO ledger_entries (account_type, account_id, booking_id, payment_id, entry_type, direction, amount, currency, created_at) VALUES
      ('gateway', NULL, 'de300000-0000-4000-8000-000500000008', 'de300000-0000-4000-8000-000700000008', 'customer_payment', 'debit', 40, 'USD', date_trunc('day', now()) - interval '8 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('provider', 'de300000-0000-4000-8000-000100000003', 'de300000-0000-4000-8000-000500000008', 'de300000-0000-4000-8000-000700000008', 'provider_earning', 'credit', 35.2, 'USD', date_trunc('day', now()) - interval '8 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('platform', NULL, 'de300000-0000-4000-8000-000500000008', 'de300000-0000-4000-8000-000700000008', 'platform_commission', 'credit', 4.8, 'USD', date_trunc('day', now()) - interval '8 days' + interval '2 hours' - interval '1 day' + interval '3 minutes');
    UPDATE bookings SET status = 'paid' WHERE id = 'de300000-0000-4000-8000-000500000008';
    UPDATE bookings SET status = 'in_progress' WHERE id = 'de300000-0000-4000-8000-000500000008';
    UPDATE bookings SET status = 'awaiting_confirmation' WHERE id = 'de300000-0000-4000-8000-000500000008';
    UPDATE bookings SET status = 'completed' WHERE id = 'de300000-0000-4000-8000-000500000008';
  END IF;
END $$;
INSERT INTO reviews (id, booking_id, customer_id, provider_id, rating, comment, created_at) VALUES ('de300000-0000-4000-8000-000600000008', 'de300000-0000-4000-8000-000500000008', 'de300000-0000-4000-8000-000300000003', 'de300000-0000-4000-8000-000100000003', 5, 'Good work and fair price. Will book again.', date_trunc('day', now()) - interval '8 days' + interval '2 hours' + interval '1 day') ON CONFLICT (id) DO NOTHING;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM bookings WHERE id = 'de300000-0000-4000-8000-000500000009') THEN
    INSERT INTO bookings (id, customer_id, provider_id, service_id, address_id, address_line, address_district, booking_type, status,
      problem_description, scheduled_start, scheduled_end, subtotal, commission_rate, commission_amount, total, currency, created_at)
    VALUES ('de300000-0000-4000-8000-000500000009', 'de300000-0000-4000-8000-000300000001', 'de300000-0000-4000-8000-000100000004', 'de300000-0000-4000-8000-000200000401', 'de300000-0000-4000-8000-000400000001', 'Street 278, house 12', 'Boeng Keng Kang', 'fixed_price', 'payment_pending',
      'Demo job', date_trunc('day', now()) - interval '9 days' + interval '2 hours', date_trunc('day', now()) - interval '9 days' + interval '2 hours' + interval '30 minutes', 6, 12.00, 0.72, 6, 'USD', date_trunc('day', now()) - interval '9 days' + interval '2 hours' - interval '1 day');
    INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, currency, qr_payload, qr_md5, expires_at, created_at)
    VALUES ('de300000-0000-4000-8000-000700000009', 'de300000-0000-4000-8000-000500000009', 'bakong', 'khqr:' || md5('de300000-0000-4000-8000-000700000009'), 'khqr', 6, 'USD', 'demo', md5('de300000-0000-4000-8000-000700000009'), date_trunc('day', now()) - interval '9 days' + interval '2 hours' - interval '23 hours', date_trunc('day', now()) - interval '9 days' + interval '2 hours' - interval '1 day');
    UPDATE payments SET status = 'succeeded', gateway_ref = 'demo-0009', paid_at = date_trunc('day', now()) - interval '9 days' + interval '2 hours' - interval '1 day' + interval '3 minutes' WHERE id = 'de300000-0000-4000-8000-000700000009';
    INSERT INTO ledger_entries (account_type, account_id, booking_id, payment_id, entry_type, direction, amount, currency, created_at) VALUES
      ('gateway', NULL, 'de300000-0000-4000-8000-000500000009', 'de300000-0000-4000-8000-000700000009', 'customer_payment', 'debit', 6, 'USD', date_trunc('day', now()) - interval '9 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('provider', 'de300000-0000-4000-8000-000100000004', 'de300000-0000-4000-8000-000500000009', 'de300000-0000-4000-8000-000700000009', 'provider_earning', 'credit', 5.28, 'USD', date_trunc('day', now()) - interval '9 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('platform', NULL, 'de300000-0000-4000-8000-000500000009', 'de300000-0000-4000-8000-000700000009', 'platform_commission', 'credit', 0.72, 'USD', date_trunc('day', now()) - interval '9 days' + interval '2 hours' - interval '1 day' + interval '3 minutes');
    UPDATE bookings SET status = 'paid' WHERE id = 'de300000-0000-4000-8000-000500000009';
    UPDATE bookings SET status = 'in_progress' WHERE id = 'de300000-0000-4000-8000-000500000009';
    UPDATE bookings SET status = 'awaiting_confirmation' WHERE id = 'de300000-0000-4000-8000-000500000009';
    UPDATE bookings SET status = 'completed' WHERE id = 'de300000-0000-4000-8000-000500000009';
  END IF;
END $$;
INSERT INTO reviews (id, booking_id, customer_id, provider_id, rating, comment, created_at) VALUES ('de300000-0000-4000-8000-000600000009', 'de300000-0000-4000-8000-000500000009', 'de300000-0000-4000-8000-000300000001', 'de300000-0000-4000-8000-000100000004', 4, 'Explained the problem clearly before starting.', date_trunc('day', now()) - interval '9 days' + interval '2 hours' + interval '1 day') ON CONFLICT (id) DO NOTHING;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM bookings WHERE id = 'de300000-0000-4000-8000-000500000010') THEN
    INSERT INTO bookings (id, customer_id, provider_id, service_id, address_id, address_line, address_district, booking_type, status,
      problem_description, scheduled_start, scheduled_end, subtotal, commission_rate, commission_amount, total, currency, created_at)
    VALUES ('de300000-0000-4000-8000-000500000010', 'de300000-0000-4000-8000-000300000002', 'de300000-0000-4000-8000-000100000004', 'de300000-0000-4000-8000-000200000402', 'de300000-0000-4000-8000-000400000002', 'Street 1986, Borey Peng Huoth', 'Sen Sok', 'fixed_price', 'payment_pending',
      'Demo job', date_trunc('day', now()) - interval '10 days' + interval '2 hours', date_trunc('day', now()) - interval '10 days' + interval '2 hours' + interval '60 minutes', 10, 12.00, 1.2, 10, 'USD', date_trunc('day', now()) - interval '10 days' + interval '2 hours' - interval '1 day');
    INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, currency, qr_payload, qr_md5, expires_at, created_at)
    VALUES ('de300000-0000-4000-8000-000700000010', 'de300000-0000-4000-8000-000500000010', 'bakong', 'khqr:' || md5('de300000-0000-4000-8000-000700000010'), 'khqr', 10, 'USD', 'demo', md5('de300000-0000-4000-8000-000700000010'), date_trunc('day', now()) - interval '10 days' + interval '2 hours' - interval '23 hours', date_trunc('day', now()) - interval '10 days' + interval '2 hours' - interval '1 day');
    UPDATE payments SET status = 'succeeded', gateway_ref = 'demo-0010', paid_at = date_trunc('day', now()) - interval '10 days' + interval '2 hours' - interval '1 day' + interval '3 minutes' WHERE id = 'de300000-0000-4000-8000-000700000010';
    INSERT INTO ledger_entries (account_type, account_id, booking_id, payment_id, entry_type, direction, amount, currency, created_at) VALUES
      ('gateway', NULL, 'de300000-0000-4000-8000-000500000010', 'de300000-0000-4000-8000-000700000010', 'customer_payment', 'debit', 10, 'USD', date_trunc('day', now()) - interval '10 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('provider', 'de300000-0000-4000-8000-000100000004', 'de300000-0000-4000-8000-000500000010', 'de300000-0000-4000-8000-000700000010', 'provider_earning', 'credit', 8.8, 'USD', date_trunc('day', now()) - interval '10 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('platform', NULL, 'de300000-0000-4000-8000-000500000010', 'de300000-0000-4000-8000-000700000010', 'platform_commission', 'credit', 1.2, 'USD', date_trunc('day', now()) - interval '10 days' + interval '2 hours' - interval '1 day' + interval '3 minutes');
    UPDATE bookings SET status = 'paid' WHERE id = 'de300000-0000-4000-8000-000500000010';
    UPDATE bookings SET status = 'in_progress' WHERE id = 'de300000-0000-4000-8000-000500000010';
    UPDATE bookings SET status = 'awaiting_confirmation' WHERE id = 'de300000-0000-4000-8000-000500000010';
    UPDATE bookings SET status = 'completed' WHERE id = 'de300000-0000-4000-8000-000500000010';
  END IF;
END $$;
INSERT INTO reviews (id, booking_id, customer_id, provider_id, rating, comment, created_at) VALUES ('de300000-0000-4000-8000-000600000010', 'de300000-0000-4000-8000-000500000010', 'de300000-0000-4000-8000-000300000002', 'de300000-0000-4000-8000-000100000004', 5, 'Clean work, no mess left behind.', date_trunc('day', now()) - interval '10 days' + interval '2 hours' + interval '1 day') ON CONFLICT (id) DO NOTHING;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM bookings WHERE id = 'de300000-0000-4000-8000-000500000011') THEN
    INSERT INTO bookings (id, customer_id, provider_id, service_id, address_id, address_line, address_district, booking_type, status,
      problem_description, scheduled_start, scheduled_end, subtotal, commission_rate, commission_amount, total, currency, created_at)
    VALUES ('de300000-0000-4000-8000-000500000011', 'de300000-0000-4000-8000-000300000003', 'de300000-0000-4000-8000-000100000005', 'de300000-0000-4000-8000-000200000501', 'de300000-0000-4000-8000-000400000003', 'Street 516, building B, room 405', 'Toul Kork', 'fixed_price', 'payment_pending',
      'Demo job', date_trunc('day', now()) - interval '11 days' + interval '2 hours', date_trunc('day', now()) - interval '11 days' + interval '2 hours' + interval '120 minutes', 20, 12.00, 2.4, 20, 'USD', date_trunc('day', now()) - interval '11 days' + interval '2 hours' - interval '1 day');
    INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, currency, qr_payload, qr_md5, expires_at, created_at)
    VALUES ('de300000-0000-4000-8000-000700000011', 'de300000-0000-4000-8000-000500000011', 'bakong', 'khqr:' || md5('de300000-0000-4000-8000-000700000011'), 'khqr', 20, 'USD', 'demo', md5('de300000-0000-4000-8000-000700000011'), date_trunc('day', now()) - interval '11 days' + interval '2 hours' - interval '23 hours', date_trunc('day', now()) - interval '11 days' + interval '2 hours' - interval '1 day');
    UPDATE payments SET status = 'succeeded', gateway_ref = 'demo-0011', paid_at = date_trunc('day', now()) - interval '11 days' + interval '2 hours' - interval '1 day' + interval '3 minutes' WHERE id = 'de300000-0000-4000-8000-000700000011';
    INSERT INTO ledger_entries (account_type, account_id, booking_id, payment_id, entry_type, direction, amount, currency, created_at) VALUES
      ('gateway', NULL, 'de300000-0000-4000-8000-000500000011', 'de300000-0000-4000-8000-000700000011', 'customer_payment', 'debit', 20, 'USD', date_trunc('day', now()) - interval '11 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('provider', 'de300000-0000-4000-8000-000100000005', 'de300000-0000-4000-8000-000500000011', 'de300000-0000-4000-8000-000700000011', 'provider_earning', 'credit', 17.6, 'USD', date_trunc('day', now()) - interval '11 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('platform', NULL, 'de300000-0000-4000-8000-000500000011', 'de300000-0000-4000-8000-000700000011', 'platform_commission', 'credit', 2.4, 'USD', date_trunc('day', now()) - interval '11 days' + interval '2 hours' - interval '1 day' + interval '3 minutes');
    UPDATE bookings SET status = 'paid' WHERE id = 'de300000-0000-4000-8000-000500000011';
    UPDATE bookings SET status = 'in_progress' WHERE id = 'de300000-0000-4000-8000-000500000011';
    UPDATE bookings SET status = 'awaiting_confirmation' WHERE id = 'de300000-0000-4000-8000-000500000011';
    UPDATE bookings SET status = 'completed' WHERE id = 'de300000-0000-4000-8000-000500000011';
  END IF;
END $$;
INSERT INTO reviews (id, booking_id, customer_id, provider_id, rating, comment, created_at) VALUES ('de300000-0000-4000-8000-000600000011', 'de300000-0000-4000-8000-000500000011', 'de300000-0000-4000-8000-000300000003', 'de300000-0000-4000-8000-000100000005', 4, 'A bit late, but the job was done well.', date_trunc('day', now()) - interval '11 days' + interval '2 hours' + interval '1 day') ON CONFLICT (id) DO NOTHING;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM bookings WHERE id = 'de300000-0000-4000-8000-000500000012') THEN
    INSERT INTO bookings (id, customer_id, provider_id, service_id, address_id, address_line, address_district, booking_type, status,
      problem_description, scheduled_start, scheduled_end, subtotal, commission_rate, commission_amount, total, currency, created_at)
    VALUES ('de300000-0000-4000-8000-000500000012', 'de300000-0000-4000-8000-000300000001', 'de300000-0000-4000-8000-000100000005', 'de300000-0000-4000-8000-000200000502', 'de300000-0000-4000-8000-000400000001', 'Street 278, house 12', 'Boeng Keng Kang', 'fixed_price', 'payment_pending',
      'Demo job', date_trunc('day', now()) - interval '12 days' + interval '2 hours', date_trunc('day', now()) - interval '12 days' + interval '2 hours' + interval '240 minutes', 35, 12.00, 4.2, 35, 'USD', date_trunc('day', now()) - interval '12 days' + interval '2 hours' - interval '1 day');
    INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, currency, qr_payload, qr_md5, expires_at, created_at)
    VALUES ('de300000-0000-4000-8000-000700000012', 'de300000-0000-4000-8000-000500000012', 'bakong', 'khqr:' || md5('de300000-0000-4000-8000-000700000012'), 'khqr', 35, 'USD', 'demo', md5('de300000-0000-4000-8000-000700000012'), date_trunc('day', now()) - interval '12 days' + interval '2 hours' - interval '23 hours', date_trunc('day', now()) - interval '12 days' + interval '2 hours' - interval '1 day');
    UPDATE payments SET status = 'succeeded', gateway_ref = 'demo-0012', paid_at = date_trunc('day', now()) - interval '12 days' + interval '2 hours' - interval '1 day' + interval '3 minutes' WHERE id = 'de300000-0000-4000-8000-000700000012';
    INSERT INTO ledger_entries (account_type, account_id, booking_id, payment_id, entry_type, direction, amount, currency, created_at) VALUES
      ('gateway', NULL, 'de300000-0000-4000-8000-000500000012', 'de300000-0000-4000-8000-000700000012', 'customer_payment', 'debit', 35, 'USD', date_trunc('day', now()) - interval '12 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('provider', 'de300000-0000-4000-8000-000100000005', 'de300000-0000-4000-8000-000500000012', 'de300000-0000-4000-8000-000700000012', 'provider_earning', 'credit', 30.8, 'USD', date_trunc('day', now()) - interval '12 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('platform', NULL, 'de300000-0000-4000-8000-000500000012', 'de300000-0000-4000-8000-000700000012', 'platform_commission', 'credit', 4.2, 'USD', date_trunc('day', now()) - interval '12 days' + interval '2 hours' - interval '1 day' + interval '3 minutes');
    UPDATE bookings SET status = 'paid' WHERE id = 'de300000-0000-4000-8000-000500000012';
    UPDATE bookings SET status = 'in_progress' WHERE id = 'de300000-0000-4000-8000-000500000012';
    UPDATE bookings SET status = 'awaiting_confirmation' WHERE id = 'de300000-0000-4000-8000-000500000012';
    UPDATE bookings SET status = 'completed' WHERE id = 'de300000-0000-4000-8000-000500000012';
  END IF;
END $$;
INSERT INTO reviews (id, booking_id, customer_id, provider_id, rating, comment, created_at) VALUES ('de300000-0000-4000-8000-000600000012', 'de300000-0000-4000-8000-000500000012', 'de300000-0000-4000-8000-000300000001', 'de300000-0000-4000-8000-000100000005', 5, 'Excellent, highly recommend!', date_trunc('day', now()) - interval '12 days' + interval '2 hours' + interval '1 day') ON CONFLICT (id) DO NOTHING;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM bookings WHERE id = 'de300000-0000-4000-8000-000500000013') THEN
    INSERT INTO bookings (id, customer_id, provider_id, service_id, address_id, address_line, address_district, booking_type, status,
      problem_description, scheduled_start, scheduled_end, subtotal, commission_rate, commission_amount, total, currency, created_at)
    VALUES ('de300000-0000-4000-8000-000500000013', 'de300000-0000-4000-8000-000300000002', 'de300000-0000-4000-8000-000100000005', 'de300000-0000-4000-8000-000200000503', 'de300000-0000-4000-8000-000400000002', 'Street 1986, Borey Peng Huoth', 'Sen Sok', 'fixed_price', 'payment_pending',
      'Demo job', date_trunc('day', now()) - interval '13 days' + interval '2 hours', date_trunc('day', now()) - interval '13 days' + interval '2 hours' + interval '180 minutes', 30, 12.00, 3.6, 30, 'USD', date_trunc('day', now()) - interval '13 days' + interval '2 hours' - interval '1 day');
    INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, currency, qr_payload, qr_md5, expires_at, created_at)
    VALUES ('de300000-0000-4000-8000-000700000013', 'de300000-0000-4000-8000-000500000013', 'bakong', 'khqr:' || md5('de300000-0000-4000-8000-000700000013'), 'khqr', 30, 'USD', 'demo', md5('de300000-0000-4000-8000-000700000013'), date_trunc('day', now()) - interval '13 days' + interval '2 hours' - interval '23 hours', date_trunc('day', now()) - interval '13 days' + interval '2 hours' - interval '1 day');
    UPDATE payments SET status = 'succeeded', gateway_ref = 'demo-0013', paid_at = date_trunc('day', now()) - interval '13 days' + interval '2 hours' - interval '1 day' + interval '3 minutes' WHERE id = 'de300000-0000-4000-8000-000700000013';
    INSERT INTO ledger_entries (account_type, account_id, booking_id, payment_id, entry_type, direction, amount, currency, created_at) VALUES
      ('gateway', NULL, 'de300000-0000-4000-8000-000500000013', 'de300000-0000-4000-8000-000700000013', 'customer_payment', 'debit', 30, 'USD', date_trunc('day', now()) - interval '13 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('provider', 'de300000-0000-4000-8000-000100000005', 'de300000-0000-4000-8000-000500000013', 'de300000-0000-4000-8000-000700000013', 'provider_earning', 'credit', 26.4, 'USD', date_trunc('day', now()) - interval '13 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('platform', NULL, 'de300000-0000-4000-8000-000500000013', 'de300000-0000-4000-8000-000700000013', 'platform_commission', 'credit', 3.6, 'USD', date_trunc('day', now()) - interval '13 days' + interval '2 hours' - interval '1 day' + interval '3 minutes');
    UPDATE bookings SET status = 'paid' WHERE id = 'de300000-0000-4000-8000-000500000013';
    UPDATE bookings SET status = 'in_progress' WHERE id = 'de300000-0000-4000-8000-000500000013';
    UPDATE bookings SET status = 'awaiting_confirmation' WHERE id = 'de300000-0000-4000-8000-000500000013';
    UPDATE bookings SET status = 'completed' WHERE id = 'de300000-0000-4000-8000-000500000013';
  END IF;
END $$;
INSERT INTO reviews (id, booking_id, customer_id, provider_id, rating, comment, created_at) VALUES ('de300000-0000-4000-8000-000600000013', 'de300000-0000-4000-8000-000500000013', 'de300000-0000-4000-8000-000300000002', 'de300000-0000-4000-8000-000100000005', 5, 'Friendly and professional.', date_trunc('day', now()) - interval '13 days' + interval '2 hours' + interval '1 day') ON CONFLICT (id) DO NOTHING;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM bookings WHERE id = 'de300000-0000-4000-8000-000500000014') THEN
    INSERT INTO bookings (id, customer_id, provider_id, service_id, address_id, address_line, address_district, booking_type, status,
      problem_description, scheduled_start, scheduled_end, subtotal, commission_rate, commission_amount, total, currency, created_at)
    VALUES ('de300000-0000-4000-8000-000500000014', 'de300000-0000-4000-8000-000300000003', 'de300000-0000-4000-8000-000100000006', 'de300000-0000-4000-8000-000200000601', 'de300000-0000-4000-8000-000400000003', 'Street 516, building B, room 405', 'Toul Kork', 'fixed_price', 'payment_pending',
      'Demo job', date_trunc('day', now()) - interval '14 days' + interval '2 hours', date_trunc('day', now()) - interval '14 days' + interval '2 hours' + interval '360 minutes', 60, 12.00, 7.2, 60, 'USD', date_trunc('day', now()) - interval '14 days' + interval '2 hours' - interval '1 day');
    INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, currency, qr_payload, qr_md5, expires_at, created_at)
    VALUES ('de300000-0000-4000-8000-000700000014', 'de300000-0000-4000-8000-000500000014', 'bakong', 'khqr:' || md5('de300000-0000-4000-8000-000700000014'), 'khqr', 60, 'USD', 'demo', md5('de300000-0000-4000-8000-000700000014'), date_trunc('day', now()) - interval '14 days' + interval '2 hours' - interval '23 hours', date_trunc('day', now()) - interval '14 days' + interval '2 hours' - interval '1 day');
    UPDATE payments SET status = 'succeeded', gateway_ref = 'demo-0014', paid_at = date_trunc('day', now()) - interval '14 days' + interval '2 hours' - interval '1 day' + interval '3 minutes' WHERE id = 'de300000-0000-4000-8000-000700000014';
    INSERT INTO ledger_entries (account_type, account_id, booking_id, payment_id, entry_type, direction, amount, currency, created_at) VALUES
      ('gateway', NULL, 'de300000-0000-4000-8000-000500000014', 'de300000-0000-4000-8000-000700000014', 'customer_payment', 'debit', 60, 'USD', date_trunc('day', now()) - interval '14 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('provider', 'de300000-0000-4000-8000-000100000006', 'de300000-0000-4000-8000-000500000014', 'de300000-0000-4000-8000-000700000014', 'provider_earning', 'credit', 52.8, 'USD', date_trunc('day', now()) - interval '14 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('platform', NULL, 'de300000-0000-4000-8000-000500000014', 'de300000-0000-4000-8000-000700000014', 'platform_commission', 'credit', 7.2, 'USD', date_trunc('day', now()) - interval '14 days' + interval '2 hours' - interval '1 day' + interval '3 minutes');
    UPDATE bookings SET status = 'paid' WHERE id = 'de300000-0000-4000-8000-000500000014';
    UPDATE bookings SET status = 'in_progress' WHERE id = 'de300000-0000-4000-8000-000500000014';
    UPDATE bookings SET status = 'awaiting_confirmation' WHERE id = 'de300000-0000-4000-8000-000500000014';
    UPDATE bookings SET status = 'completed' WHERE id = 'de300000-0000-4000-8000-000500000014';
  END IF;
END $$;
INSERT INTO reviews (id, booking_id, customer_id, provider_id, rating, comment, created_at) VALUES ('de300000-0000-4000-8000-000600000014', 'de300000-0000-4000-8000-000500000014', 'de300000-0000-4000-8000-000300000003', 'de300000-0000-4000-8000-000100000006', 5, 'Came on time and fixed it fast. Very polite.', date_trunc('day', now()) - interval '14 days' + interval '2 hours' + interval '1 day') ON CONFLICT (id) DO NOTHING;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM bookings WHERE id = 'de300000-0000-4000-8000-000500000015') THEN
    INSERT INTO bookings (id, customer_id, provider_id, service_id, address_id, address_line, address_district, booking_type, status,
      problem_description, scheduled_start, scheduled_end, subtotal, commission_rate, commission_amount, total, currency, created_at)
    VALUES ('de300000-0000-4000-8000-000500000015', 'de300000-0000-4000-8000-000300000001', 'de300000-0000-4000-8000-000100000006', 'de300000-0000-4000-8000-000200000602', 'de300000-0000-4000-8000-000400000001', 'Street 278, house 12', 'Boeng Keng Kang', 'fixed_price', 'payment_pending',
      'Demo job', date_trunc('day', now()) - interval '15 days' + interval '2 hours', date_trunc('day', now()) - interval '15 days' + interval '2 hours' + interval '120 minutes', 25, 12.00, 3.0, 25, 'USD', date_trunc('day', now()) - interval '15 days' + interval '2 hours' - interval '1 day');
    INSERT INTO payments (id, booking_id, gateway, idempotency_key, method, amount, currency, qr_payload, qr_md5, expires_at, created_at)
    VALUES ('de300000-0000-4000-8000-000700000015', 'de300000-0000-4000-8000-000500000015', 'bakong', 'khqr:' || md5('de300000-0000-4000-8000-000700000015'), 'khqr', 25, 'USD', 'demo', md5('de300000-0000-4000-8000-000700000015'), date_trunc('day', now()) - interval '15 days' + interval '2 hours' - interval '23 hours', date_trunc('day', now()) - interval '15 days' + interval '2 hours' - interval '1 day');
    UPDATE payments SET status = 'succeeded', gateway_ref = 'demo-0015', paid_at = date_trunc('day', now()) - interval '15 days' + interval '2 hours' - interval '1 day' + interval '3 minutes' WHERE id = 'de300000-0000-4000-8000-000700000015';
    INSERT INTO ledger_entries (account_type, account_id, booking_id, payment_id, entry_type, direction, amount, currency, created_at) VALUES
      ('gateway', NULL, 'de300000-0000-4000-8000-000500000015', 'de300000-0000-4000-8000-000700000015', 'customer_payment', 'debit', 25, 'USD', date_trunc('day', now()) - interval '15 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('provider', 'de300000-0000-4000-8000-000100000006', 'de300000-0000-4000-8000-000500000015', 'de300000-0000-4000-8000-000700000015', 'provider_earning', 'credit', 22.0, 'USD', date_trunc('day', now()) - interval '15 days' + interval '2 hours' - interval '1 day' + interval '3 minutes'),
      ('platform', NULL, 'de300000-0000-4000-8000-000500000015', 'de300000-0000-4000-8000-000700000015', 'platform_commission', 'credit', 3.0, 'USD', date_trunc('day', now()) - interval '15 days' + interval '2 hours' - interval '1 day' + interval '3 minutes');
    UPDATE bookings SET status = 'paid' WHERE id = 'de300000-0000-4000-8000-000500000015';
    UPDATE bookings SET status = 'in_progress' WHERE id = 'de300000-0000-4000-8000-000500000015';
    UPDATE bookings SET status = 'awaiting_confirmation' WHERE id = 'de300000-0000-4000-8000-000500000015';
    UPDATE bookings SET status = 'completed' WHERE id = 'de300000-0000-4000-8000-000500000015';
  END IF;
END $$;
INSERT INTO reviews (id, booking_id, customer_id, provider_id, rating, comment, created_at) VALUES ('de300000-0000-4000-8000-000600000015', 'de300000-0000-4000-8000-000500000015', 'de300000-0000-4000-8000-000300000001', 'de300000-0000-4000-8000-000100000006', 5, 'Good work and fair price. Will book again.', date_trunc('day', now()) - interval '15 days' + interval '2 hours' + interval '1 day') ON CONFLICT (id) DO NOTHING;

COMMIT;

SELECT 'Demo data ready: ' || (SELECT count(*) FROM users WHERE email LIKE '%@camcare.test') || ' accounts, ' ||
  (SELECT count(*) FROM services s JOIN users u ON u.id = s.provider_id WHERE u.email LIKE '%@camcare.test') || ' services, ' ||
  (SELECT count(*) FROM payments WHERE id::text LIKE 'de300000-0000-4000-8000-0007%' AND status = 'succeeded') || ' paid jobs.' AS result;
