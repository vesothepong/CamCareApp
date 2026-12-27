-- Ask up to 3 providers: one price request sent to several providers. Each provider gets their own booking; the bookings
-- share request_group_id, so the customer can compare the prices and the others close when one of them is paid.
-- Safe to run more than once: psql -v ON_ERROR_STOP=1 -f 022_ask_several.sql
BEGIN;

ALTER TABLE bookings ADD COLUMN IF NOT EXISTS request_group_id uuid;

CREATE INDEX IF NOT EXISTS ix_bookings_request_group ON bookings (request_group_id) WHERE request_group_id IS NOT NULL;

COMMIT;
