-- One chat per customer and provider (it was one per booking, plus one for questions before booking), and the exact
-- place of a job as a pin on the map.
-- Run once on a database that has 011: psql -v ON_ERROR_STOP=1 -f 012_one_chat_and_map_pin.sql
BEGIN;

-- ---------- One chat per customer and provider ----------
-- A quotation card must belong to a booking of the same two people (it used to be: to the chat's own booking).
CREATE OR REPLACE FUNCTION message_quotation_matches() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE v_customer uuid; v_provider uuid;
BEGIN
  IF NEW.quotation_version_id IS NULL THEN
    RETURN NEW;
  END IF;
  SELECT customer_id, provider_id INTO v_customer, v_provider FROM conversations WHERE id = NEW.conversation_id;
  IF NOT EXISTS (
       SELECT 1 FROM quotation_versions v JOIN quotations q ON q.id = v.quotation_id JOIN bookings b ON b.id = q.booking_id
        WHERE v.id = NEW.quotation_version_id AND b.customer_id = v_customer AND b.provider_id = v_provider) THEN
    RAISE EXCEPTION 'quotation version % does not belong to a booking of the people in conversation %', NEW.quotation_version_id, NEW.conversation_id
      USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  IF NEW.kind = 'quotation' AND NEW.sender_id <> v_provider THEN
    RAISE EXCEPTION 'only the provider posts quotation cards' USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  RETURN NEW;
END $$;

-- Chats of the same two people are joined into their oldest one. Messages keep their time, so they line up in order.
CREATE TEMP TABLE chat_merge ON COMMIT DROP AS
SELECT id, first_value(id) OVER (PARTITION BY customer_id, provider_id ORDER BY created_at, id) AS keep_id FROM conversations;

UPDATE messages m SET conversation_id = c.keep_id FROM chat_merge c WHERE m.conversation_id = c.id AND c.id <> c.keep_id;
UPDATE notifications n SET conversation_id = c.keep_id FROM chat_merge c WHERE n.conversation_id = c.id AND c.id <> c.keep_id;
DELETE FROM conversations USING chat_merge c WHERE conversations.id = c.id AND c.id <> c.keep_id;

DROP TRIGGER conversations_match_booking ON conversations;
DROP FUNCTION conversation_check();
DROP INDEX conversations_enquiry_uq;
ALTER TABLE conversations DROP COLUMN booking_id;
ALTER TABLE conversations ADD CONSTRAINT conversations_pair_uq UNIQUE (customer_id, provider_id);
DROP INDEX conversations_customer_idx; -- the unique pair starts with customer_id

-- ---------- The place of the job ----------
ALTER TABLE bookings
  ADD COLUMN latitude  numeric(9,6) CHECK (latitude BETWEEN -90 AND 90),
  ADD COLUMN longitude numeric(9,6) CHECK (longitude BETWEEN -180 AND 180),
  ADD CONSTRAINT bookings_pin_complete CHECK ((latitude IS NULL) = (longitude IS NULL));

COMMIT;
