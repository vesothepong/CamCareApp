-- The price is agreed in the chat before anyone travels: a price request is a card in the chat, with its photos, and the
-- provider's visit before a price is gone (so the visit-time question of 019 is too).
-- Safe to run more than once: psql -v ON_ERROR_STOP=1 -f 020_price_first.sql
BEGIN;

ALTER TABLE messages ADD COLUMN IF NOT EXISTS booking_id uuid REFERENCES bookings (id);
CREATE INDEX IF NOT EXISTS messages_booking_idx ON messages (booking_id) WHERE booking_id IS NOT NULL;

-- The card of a request, and its photos, belong to a booking of the same two people and come from the customer.
CREATE OR REPLACE FUNCTION message_booking_matches() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.booking_id IS NOT NULL AND NOT EXISTS (
       SELECT 1 FROM conversations c JOIN bookings b ON b.customer_id = c.customer_id AND b.provider_id = c.provider_id
        WHERE c.id = NEW.conversation_id AND b.id = NEW.booking_id AND NEW.sender_id = b.customer_id) THEN
    RAISE EXCEPTION 'booking % is not a request of the sender in conversation %', NEW.booking_id, NEW.conversation_id
      USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS messages_booking_matches ON messages;
CREATE TRIGGER messages_booking_matches BEFORE INSERT OR UPDATE OF booking_id, conversation_id, sender_id ON messages
  FOR EACH ROW EXECUTE FUNCTION message_booking_matches();

ALTER TABLE bookings DROP CONSTRAINT IF EXISTS bookings_proposed_visit;
ALTER TABLE bookings
  DROP COLUMN IF EXISTS proposed_visit_start,
  DROP COLUMN IF EXISTS proposed_visit_end,
  DROP COLUMN IF EXISTS proposed_visit_reason;

COMMIT;
