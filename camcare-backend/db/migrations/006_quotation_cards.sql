-- CamCare migration 006: quotation cards in the booking chat.
-- A message can point to the quotation version it is about (the card a provider posts, and the note after the customer decides).
-- Apply after 005_khqr_payments.sql:  psql -v ON_ERROR_STOP=1 -f db/migrations/006_quotation_cards.sql <database>

ALTER TABLE messages ADD COLUMN quotation_version_id uuid REFERENCES quotation_versions (id);

ALTER TABLE messages DROP CONSTRAINT messages_has_content;
ALTER TABLE messages
  ADD CONSTRAINT messages_has_content CHECK (body IS NOT NULL OR attachment_id IS NOT NULL OR quotation_version_id IS NOT NULL),
  ADD CONSTRAINT messages_quotation_card CHECK (kind <> 'quotation' OR quotation_version_id IS NOT NULL),
  ADD CONSTRAINT messages_photo CHECK (kind <> 'photo' OR attachment_id IS NOT NULL);

CREATE INDEX messages_quotation_version_idx ON messages (quotation_version_id) WHERE quotation_version_id IS NOT NULL;

-- A card may only point to a quotation of the chat's own booking, and only the provider posts quotation cards.
CREATE FUNCTION message_quotation_matches() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE v_chat_booking uuid; v_provider uuid; v_quote_booking uuid;
BEGIN
  IF NEW.quotation_version_id IS NULL THEN
    RETURN NEW;
  END IF;
  SELECT booking_id, provider_id INTO v_chat_booking, v_provider FROM conversations WHERE id = NEW.conversation_id;
  SELECT q.booking_id INTO v_quote_booking
    FROM quotation_versions v JOIN quotations q ON q.id = v.quotation_id
   WHERE v.id = NEW.quotation_version_id;
  IF v_chat_booking IS NULL OR v_quote_booking IS DISTINCT FROM v_chat_booking THEN
    RAISE EXCEPTION 'quotation version % does not belong to the booking of conversation %', NEW.quotation_version_id, NEW.conversation_id
      USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  IF NEW.kind = 'quotation' AND NEW.sender_id <> v_provider THEN
    RAISE EXCEPTION 'only the provider posts quotation cards' USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  RETURN NEW;
END $$;

CREATE TRIGGER messages_quotation_matches BEFORE INSERT OR UPDATE OF quotation_version_id, conversation_id, kind, sender_id ON messages
  FOR EACH ROW EXECUTE FUNCTION message_quotation_matches();
