-- CamCare PostgreSQL schema v0.1 (tested on PostgreSQL 16)
-- Run with: psql -v ON_ERROR_STOP=1 -f camcare-schema.sql <database>
-- Sections: 1 extensions and enums, 2 tables, 3 indexes, 4 guard functions and triggers,
--           5 roles and permissions, 6 seed data.

-- =====================================================================
-- 1. Extensions and enum types
-- =====================================================================
CREATE EXTENSION IF NOT EXISTS btree_gist;

CREATE TYPE user_role AS ENUM ('customer', 'provider', 'admin');
CREATE TYPE provider_status AS ENUM ('draft', 'pending', 'verified', 'rejected', 'suspended');
CREATE TYPE provider_type AS ENUM ('individual', 'company');
CREATE TYPE doc_status AS ENUM ('pending', 'approved', 'rejected');
CREATE TYPE booking_type AS ENUM ('fixed_price', 'quote_based');
CREATE TYPE price_model AS ENUM ('fixed', 'hourly', 'quote');
CREATE TYPE booking_status AS ENUM (
  'requested', 'accepted', 'inspection_scheduled', 'quoted', 'payment_pending', 'paid',
  'in_progress', 'awaiting_confirmation', 'completed', 'declined', 'expired', 'rejected',
  'cancelled', 'disputed', 'refunded');
CREATE TYPE quotation_status AS ENUM ('pending', 'accepted', 'revision_requested', 'rejected', 'expired', 'superseded');
CREATE TYPE line_kind AS ENUM ('labor', 'material', 'extra', 'inspection');
CREATE TYPE message_kind AS ENUM ('text', 'photo', 'system', 'quotation');
CREATE TYPE payment_status AS ENUM ('pending', 'succeeded', 'failed', 'refunded', 'partially_refunded');
CREATE TYPE payment_method AS ENUM ('khqr', 'card');
CREATE TYPE ledger_account AS ENUM ('customer', 'platform', 'provider', 'gateway');
CREATE TYPE ledger_direction AS ENUM ('debit', 'credit');
CREATE TYPE ledger_entry_type AS ENUM ('customer_payment', 'platform_commission', 'provider_earning', 'gateway_fee', 'refund', 'payout');
CREATE TYPE refund_status AS ENUM ('pending', 'succeeded', 'failed');
CREATE TYPE payout_status AS ENUM ('requested', 'processing', 'paid', 'failed');
CREATE TYPE payout_account_type AS ENUM ('bank', 'wallet');
CREATE TYPE dispute_status AS ENUM ('open', 'resolved');
CREATE TYPE dispute_decision AS ENUM ('refund', 'partial_refund', 'release');
CREATE TYPE commission_scope AS ENUM ('global', 'category', 'provider');
CREATE TYPE promo_type AS ENUM ('percent', 'fixed');
CREATE TYPE notification_channel AS ENUM ('push', 'in_app', 'sms', 'email');

CREATE SEQUENCE booking_code_seq START 1000;

-- =====================================================================
-- 2. Tables
-- =====================================================================

-- ---------- Identity and profiles ----------
CREATE TABLE users (
  id            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  phone         varchar(20) UNIQUE,
  email         varchar(255),
  password_hash varchar(255),
  display_name  varchar(100) NOT NULL,
  language      char(2) NOT NULL DEFAULT 'km' CHECK (language IN ('en', 'km')),
  status        varchar(20) NOT NULL DEFAULT 'active' CHECK (status IN ('active', 'suspended', 'deleted')),
  created_at    timestamptz NOT NULL DEFAULT now(),
  updated_at    timestamptz NOT NULL DEFAULT now(),
  deleted_at    timestamptz,
  CONSTRAINT users_phone_or_email CHECK (phone IS NOT NULL OR email IS NOT NULL)
);

CREATE TABLE user_roles (
  user_id uuid NOT NULL REFERENCES users (id) ON DELETE CASCADE,
  role    user_role NOT NULL,
  PRIMARY KEY (user_id, role)
);

CREATE TABLE refresh_tokens (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  user_id     uuid NOT NULL REFERENCES users (id) ON DELETE CASCADE,
  token_hash  varchar(128) NOT NULL UNIQUE,
  family_id   uuid NOT NULL,
  expires_at  timestamptz NOT NULL,
  revoked_at  timestamptz,
  replaced_by uuid,
  created_at  timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE device_tokens (
  id           uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  user_id      uuid NOT NULL REFERENCES users (id) ON DELETE CASCADE,
  platform     varchar(10) NOT NULL,
  token        varchar(512) NOT NULL,
  last_seen_at timestamptz,
  UNIQUE (user_id, token)
);

CREATE TABLE provider_profiles (
  user_id              uuid PRIMARY KEY REFERENCES users (id),
  business_name        varchar(150) NOT NULL,
  provider_type        provider_type NOT NULL,
  bio                  text,
  status               provider_status NOT NULL DEFAULT 'draft',
  rating_avg           numeric(3,2) NOT NULL DEFAULT 0 CHECK (rating_avg BETWEEN 0 AND 5),
  rating_count         int NOT NULL DEFAULT 0 CHECK (rating_count >= 0),
  avg_response_minutes int CHECK (avg_response_minutes >= 0),
  verified_at          timestamptz,
  created_at           timestamptz NOT NULL DEFAULT now(),
  updated_at           timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE customer_profiles (
  user_id            uuid PRIMARY KEY REFERENCES users (id),
  default_address_id uuid,
  created_at         timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE addresses (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  customer_id uuid NOT NULL REFERENCES customer_profiles (user_id) ON DELETE CASCADE,
  label       varchar(50),
  line        varchar(255) NOT NULL,
  district    varchar(60) NOT NULL,
  latitude    numeric(9,6) CHECK (latitude BETWEEN -90 AND 90),
  longitude   numeric(9,6) CHECK (longitude BETWEEN -180 AND 180),
  notes       varchar(255)
);

ALTER TABLE customer_profiles
  ADD CONSTRAINT customer_profiles_default_address_fk
  FOREIGN KEY (default_address_id) REFERENCES addresses (id) ON DELETE SET NULL
  DEFERRABLE INITIALLY DEFERRED;

CREATE TABLE provider_documents (
  id            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  provider_id   uuid NOT NULL REFERENCES provider_profiles (user_id),
  doc_type      varchar(30) NOT NULL,
  file_key      varchar(255) NOT NULL,
  status        doc_status NOT NULL DEFAULT 'pending',
  reviewed_by   uuid REFERENCES users (id),
  reject_reason text,
  created_at    timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT provider_documents_reject_reason CHECK (status <> 'rejected' OR reject_reason IS NOT NULL)
);

CREATE TABLE provider_verifications (
  id            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  provider_id   uuid NOT NULL REFERENCES provider_profiles (user_id),
  status        doc_status NOT NULL DEFAULT 'pending',
  decided_by    uuid REFERENCES users (id),
  decision_note text,
  submitted_at  timestamptz NOT NULL DEFAULT now(),
  decided_at    timestamptz,
  CONSTRAINT provider_verifications_decided CHECK (status = 'pending' OR (decided_by IS NOT NULL AND decided_at IS NOT NULL))
);

-- ---------- Catalog and scheduling ----------
CREATE TABLE categories (
  id                   uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  parent_id            uuid REFERENCES categories (id),
  name_en              varchar(100) NOT NULL UNIQUE,
  name_km              varchar(100),
  icon_key             varchar(60),
  default_booking_type booking_type NOT NULL,
  commission_override  numeric(5,2) CHECK (commission_override BETWEEN 0 AND 100),
  is_active            boolean NOT NULL DEFAULT true,
  sort_order           int NOT NULL DEFAULT 0
);

CREATE TABLE category_document_rules (
  category_id uuid NOT NULL REFERENCES categories (id),
  doc_type    varchar(30) NOT NULL,
  is_required boolean NOT NULL DEFAULT true,
  PRIMARY KEY (category_id, doc_type)
);

CREATE TABLE provider_categories (
  provider_id uuid NOT NULL REFERENCES provider_profiles (user_id),
  category_id uuid NOT NULL REFERENCES categories (id),
  status      doc_status NOT NULL DEFAULT 'pending',
  PRIMARY KEY (provider_id, category_id)
);

CREATE TABLE services (
  id               uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  provider_id      uuid NOT NULL REFERENCES provider_profiles (user_id),
  category_id      uuid NOT NULL REFERENCES categories (id),
  title_en         varchar(150) NOT NULL,
  title_km         varchar(150),
  description      text,
  booking_type     booking_type NOT NULL,
  price_model      price_model NOT NULL,
  base_price       numeric(12,2) CHECK (base_price >= 0),
  currency         char(3) NOT NULL DEFAULT 'USD' CHECK (currency = upper(currency)),
  duration_minutes int CHECK (duration_minutes > 0),
  is_active        boolean NOT NULL DEFAULT true,
  CONSTRAINT services_fixed_needs_price CHECK (booking_type <> 'fixed_price' OR base_price IS NOT NULL)
);

CREATE TABLE service_areas (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  provider_id uuid NOT NULL REFERENCES provider_profiles (user_id),
  district    varchar(60) NOT NULL,
  UNIQUE (provider_id, district)
);

CREATE TABLE working_hours (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  provider_id uuid NOT NULL REFERENCES provider_profiles (user_id),
  weekday     smallint NOT NULL CHECK (weekday BETWEEN 0 AND 6),
  start_time  time NOT NULL,
  end_time    time NOT NULL,
  CONSTRAINT working_hours_order CHECK (end_time > start_time)
);

CREATE TABLE time_off (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  provider_id uuid NOT NULL REFERENCES provider_profiles (user_id),
  starts_at   timestamptz NOT NULL,
  ends_at     timestamptz NOT NULL,
  reason      varchar(200),
  CONSTRAINT time_off_order CHECK (ends_at > starts_at)
);

CREATE TABLE promo_codes (
  id         uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  code       varchar(30) NOT NULL UNIQUE,
  type       promo_type NOT NULL,
  value      numeric(12,2) NOT NULL CHECK (value >= 0),
  valid_from timestamptz,
  valid_to   timestamptz,
  max_uses   int CHECK (max_uses > 0),
  used_count int NOT NULL DEFAULT 0 CHECK (used_count >= 0),
  CONSTRAINT promo_percent_range CHECK (type <> 'percent' OR value <= 100),
  CONSTRAINT promo_dates CHECK (valid_to IS NULL OR valid_from IS NULL OR valid_to > valid_from)
);

CREATE TABLE commission_rules (
  id             uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  scope          commission_scope NOT NULL,
  scope_id       uuid,
  rate_percent   numeric(5,2) NOT NULL DEFAULT 12.00 CHECK (rate_percent BETWEEN 0 AND 100),
  effective_from timestamptz NOT NULL,
  CONSTRAINT commission_scope_id CHECK ((scope = 'global') = (scope_id IS NULL))
);

-- ---------- Booking and quotation ----------
CREATE TABLE bookings (
  id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  code                varchar(12) NOT NULL UNIQUE DEFAULT ('CC-' || nextval('booking_code_seq')::text),
  customer_id         uuid NOT NULL REFERENCES customer_profiles (user_id),
  provider_id         uuid NOT NULL REFERENCES provider_profiles (user_id),
  service_id          uuid NOT NULL REFERENCES services (id),
  address_id          uuid REFERENCES addresses (id) ON DELETE SET NULL,
  address_line        varchar(255) NOT NULL,
  address_district    varchar(60) NOT NULL,
  booking_type        booking_type NOT NULL,
  status              booking_status NOT NULL DEFAULT 'requested',
  problem_description text,
  scheduled_start     timestamptz,
  scheduled_end       timestamptz,
  accepted_version_id uuid,
  subtotal            numeric(12,2),
  commission_rate     numeric(5,2),
  commission_amount   numeric(12,2),
  total               numeric(12,2),
  currency            char(3) NOT NULL DEFAULT 'USD' CHECK (currency = upper(currency)),
  promo_id            uuid REFERENCES promo_codes (id),
  cancel_reason       text,
  row_version         int NOT NULL DEFAULT 1,
  created_at          timestamptz NOT NULL DEFAULT now(),
  updated_at          timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT bookings_not_self CHECK (customer_id <> provider_id),
  CONSTRAINT bookings_schedule CHECK ((scheduled_start IS NULL) = (scheduled_end IS NULL)
                                      AND (scheduled_end IS NULL OR scheduled_end > scheduled_start)),
  CONSTRAINT bookings_money CHECK (
    (subtotal IS NULL AND commission_rate IS NULL AND commission_amount IS NULL AND total IS NULL)
    OR (subtotal >= 0 AND total >= 0 AND commission_rate BETWEEN 0 AND 100
        AND commission_amount = round(total * commission_rate / 100, 2))),
  -- BR-09: a provider cannot hold two overlapping slots.
  CONSTRAINT no_double_booking EXCLUDE USING gist (
    provider_id WITH =,
    tstzrange(scheduled_start, scheduled_end) WITH &&
  ) WHERE (status IN ('payment_pending', 'paid', 'in_progress', 'awaiting_confirmation')
           AND scheduled_start IS NOT NULL)
);

CREATE TABLE booking_status_transitions (
  from_status booking_status NOT NULL,
  to_status   booking_status NOT NULL,
  PRIMARY KEY (from_status, to_status)
);

CREATE TABLE booking_status_history (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  booking_id  uuid NOT NULL REFERENCES bookings (id),
  from_status booking_status,
  to_status   booking_status NOT NULL,
  actor_id    uuid REFERENCES users (id),
  note        text,
  created_at  timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE inspections (
  id           uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  booking_id   uuid NOT NULL UNIQUE REFERENCES bookings (id),
  scheduled_at timestamptz NOT NULL,
  fee_amount   numeric(12,2) NOT NULL DEFAULT 0 CHECK (fee_amount >= 0),
  completed_at timestamptz
);

CREATE TABLE attachments (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  uploader_id uuid NOT NULL REFERENCES users (id),
  file_key    varchar(255) NOT NULL,
  mime_type   varchar(100) NOT NULL,
  size_bytes  bigint NOT NULL CHECK (size_bytes > 0),
  created_at  timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE quotations (
  id         uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  booking_id uuid NOT NULL UNIQUE REFERENCES bookings (id),
  status     quotation_status NOT NULL DEFAULT 'pending',
  created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE quotation_versions (
  id            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  quotation_id  uuid NOT NULL REFERENCES quotations (id),
  version_no    int NOT NULL CHECK (version_no > 0),
  status        quotation_status NOT NULL DEFAULT 'pending',
  total         numeric(12,2) NOT NULL CHECK (total >= 0),
  valid_until   timestamptz NOT NULL,
  note          text,
  supersedes_id uuid REFERENCES quotation_versions (id),
  created_at    timestamptz NOT NULL DEFAULT now(),
  UNIQUE (quotation_id, version_no)
);

CREATE TABLE quotation_line_items (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  version_id  uuid NOT NULL REFERENCES quotation_versions (id),
  kind        line_kind NOT NULL,
  description varchar(200) NOT NULL,
  quantity    numeric(8,2) NOT NULL DEFAULT 1 CHECK (quantity > 0),
  unit_price  numeric(12,2) NOT NULL CHECK (unit_price >= 0),
  amount      numeric(12,2) NOT NULL,
  CONSTRAINT line_amount_matches CHECK (amount = round(quantity * unit_price, 2))
);

ALTER TABLE bookings
  ADD CONSTRAINT bookings_accepted_version_fk
  FOREIGN KEY (accepted_version_id) REFERENCES quotation_versions (id);

-- ---------- Messaging ----------
CREATE TABLE conversations (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  booking_id  uuid UNIQUE REFERENCES bookings (id),
  customer_id uuid NOT NULL REFERENCES customer_profiles (user_id),
  provider_id uuid NOT NULL REFERENCES provider_profiles (user_id),
  created_at  timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT conversations_not_self CHECK (customer_id <> provider_id)
);

CREATE TABLE messages (
  id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  conversation_id uuid NOT NULL REFERENCES conversations (id),
  sender_id       uuid NOT NULL REFERENCES users (id),
  kind            message_kind NOT NULL DEFAULT 'text',
  body            text,
  attachment_id   uuid REFERENCES attachments (id),
  sent_at         timestamptz NOT NULL DEFAULT now(),
  read_at         timestamptz,
  CONSTRAINT messages_has_content CHECK (body IS NOT NULL OR attachment_id IS NOT NULL)
);

-- ---------- Money ----------
CREATE TABLE payments (
  id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  booking_id      uuid NOT NULL REFERENCES bookings (id),
  gateway         varchar(30) NOT NULL,
  gateway_ref     varchar(100),
  idempotency_key varchar(100) NOT NULL UNIQUE,
  method          payment_method NOT NULL,
  amount          numeric(12,2) NOT NULL CHECK (amount > 0),
  currency        char(3) NOT NULL DEFAULT 'USD' CHECK (currency = upper(currency)),
  status          payment_status NOT NULL DEFAULT 'pending',
  paid_at         timestamptz,
  created_at      timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT payments_paid_at CHECK (status <> 'succeeded' OR paid_at IS NOT NULL)
);

CREATE TABLE payment_events (
  id               uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  payment_id       uuid REFERENCES payments (id),
  gateway_event_id varchar(100) NOT NULL UNIQUE,
  payload          jsonb NOT NULL,
  received_at      timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE ledger_entries (
  id           uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  account_type ledger_account NOT NULL,
  account_id   uuid,
  booking_id   uuid REFERENCES bookings (id),
  payment_id   uuid REFERENCES payments (id),
  entry_type   ledger_entry_type NOT NULL,
  direction    ledger_direction NOT NULL,
  amount       numeric(12,2) NOT NULL CHECK (amount > 0),
  currency     char(3) NOT NULL DEFAULT 'USD' CHECK (currency = upper(currency)),
  created_at   timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE refunds (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  payment_id  uuid NOT NULL REFERENCES payments (id),
  amount      numeric(12,2) NOT NULL CHECK (amount > 0),
  reason      text,
  status      refund_status NOT NULL DEFAULT 'pending',
  gateway_ref varchar(100),
  decided_by  uuid REFERENCES users (id),
  created_at  timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE payout_accounts (
  id            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  provider_id   uuid NOT NULL REFERENCES provider_profiles (user_id),
  type          payout_account_type NOT NULL,
  account_name  varchar(150) NOT NULL,
  protected_ref varchar(255) NOT NULL,   -- encrypted or tokenized, never logged
  created_at    timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE payouts (
  id             uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  provider_id    uuid NOT NULL REFERENCES provider_profiles (user_id),
  account_id     uuid NOT NULL REFERENCES payout_accounts (id),
  amount         numeric(12,2) NOT NULL CHECK (amount > 0),
  currency       char(3) NOT NULL DEFAULT 'USD' CHECK (currency = upper(currency)),
  status         payout_status NOT NULL DEFAULT 'requested',
  requested_at   timestamptz NOT NULL DEFAULT now(),
  paid_at        timestamptz,
  failure_reason varchar(255)
);

-- ---------- Trust and system ----------
CREATE TABLE reviews (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  booking_id  uuid NOT NULL UNIQUE REFERENCES bookings (id),
  customer_id uuid NOT NULL REFERENCES customer_profiles (user_id),
  provider_id uuid NOT NULL REFERENCES provider_profiles (user_id),
  rating      smallint NOT NULL CHECK (rating BETWEEN 1 AND 5),
  comment     text,
  is_hidden   boolean NOT NULL DEFAULT false,
  created_at  timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE disputes (
  id            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  booking_id    uuid NOT NULL REFERENCES bookings (id),
  opened_by     uuid NOT NULL REFERENCES users (id),
  reason        text NOT NULL,
  status        dispute_status NOT NULL DEFAULT 'open',
  decision      dispute_decision,
  refund_amount numeric(12,2) CHECK (refund_amount >= 0),
  decided_by    uuid REFERENCES users (id),
  decided_at    timestamptz,
  created_at    timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT disputes_resolution CHECK (
    (status = 'open' AND decision IS NULL AND decided_by IS NULL AND decided_at IS NULL)
    OR (status = 'resolved' AND decision IS NOT NULL AND decided_by IS NOT NULL AND decided_at IS NOT NULL))
);

CREATE TABLE dispute_evidence (
  id            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  dispute_id    uuid NOT NULL REFERENCES disputes (id),
  attachment_id uuid NOT NULL REFERENCES attachments (id),
  note          varchar(255)
);

CREATE TABLE notifications (
  id         uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  user_id    uuid NOT NULL REFERENCES users (id),
  kind       varchar(40) NOT NULL,
  title      varchar(150) NOT NULL,
  body       text,
  data       jsonb,
  channel    notification_channel NOT NULL,
  sent_at    timestamptz,
  read_at    timestamptz,
  created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE outbox_messages (
  id           uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  type         varchar(60) NOT NULL,
  payload      jsonb NOT NULL,
  created_at   timestamptz NOT NULL DEFAULT now(),
  processed_at timestamptz
);

CREATE TABLE audit_logs (
  id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  actor_id    uuid REFERENCES users (id),
  action      varchar(80) NOT NULL,
  entity_type varchar(60) NOT NULL,
  entity_id   uuid,
  before_data jsonb,
  after_data  jsonb,
  ip_address  inet,
  created_at  timestamptz NOT NULL DEFAULT now()
);

-- =====================================================================
-- 3. Indexes
-- =====================================================================
CREATE UNIQUE INDEX users_email_lower_uq ON users (lower(email)) WHERE email IS NOT NULL;
CREATE INDEX refresh_tokens_user_idx ON refresh_tokens (user_id);
CREATE INDEX refresh_tokens_family_idx ON refresh_tokens (family_id);
CREATE INDEX provider_profiles_search_idx ON provider_profiles (status, rating_avg DESC);
CREATE INDEX provider_documents_provider_idx ON provider_documents (provider_id, status);
CREATE INDEX provider_verifications_status_idx ON provider_verifications (status);
CREATE INDEX services_category_idx ON services (category_id, is_active);
CREATE INDEX services_provider_idx ON services (provider_id);
CREATE INDEX working_hours_idx ON working_hours (provider_id, weekday);
CREATE INDEX time_off_idx ON time_off (provider_id, starts_at);
CREATE INDEX addresses_customer_idx ON addresses (customer_id);
CREATE INDEX commission_rules_idx ON commission_rules (scope, scope_id, effective_from DESC);
CREATE INDEX bookings_customer_idx ON bookings (customer_id, status);
CREATE INDEX bookings_provider_idx ON bookings (provider_id, status);
CREATE INDEX bookings_provider_time_idx ON bookings (provider_id, scheduled_start);
CREATE INDEX bookings_status_updated_idx ON bookings (status, updated_at);
CREATE INDEX booking_status_history_idx ON booking_status_history (booking_id, created_at);
-- BR-05: only one pending offer per quotation at a time.
CREATE UNIQUE INDEX quotation_one_pending_version_uq ON quotation_versions (quotation_id) WHERE status = 'pending';
CREATE INDEX quotation_line_items_idx ON quotation_line_items (version_id);
-- One open enquiry chat per customer and provider pair.
CREATE UNIQUE INDEX conversations_enquiry_uq ON conversations (customer_id, provider_id) WHERE booking_id IS NULL;
CREATE INDEX conversations_customer_idx ON conversations (customer_id);
CREATE INDEX conversations_provider_idx ON conversations (provider_id);
CREATE INDEX messages_conversation_idx ON messages (conversation_id, sent_at);
CREATE INDEX payments_gateway_ref_idx ON payments (gateway_ref);
CREATE INDEX payments_booking_idx ON payments (booking_id);
CREATE INDEX ledger_account_idx ON ledger_entries (account_type, account_id, created_at);
CREATE INDEX ledger_booking_idx ON ledger_entries (booking_id);
CREATE INDEX payouts_provider_idx ON payouts (provider_id, status);
CREATE INDEX reviews_provider_idx ON reviews (provider_id, created_at DESC);
CREATE INDEX disputes_status_idx ON disputes (status);
CREATE UNIQUE INDEX disputes_one_open_per_booking_uq ON disputes (booking_id) WHERE status = 'open';
CREATE INDEX notifications_unread_idx ON notifications (user_id) WHERE read_at IS NULL;
CREATE INDEX outbox_unprocessed_idx ON outbox_messages (created_at) WHERE processed_at IS NULL;
CREATE INDEX audit_entity_idx ON audit_logs (entity_type, entity_id);
CREATE INDEX audit_actor_idx ON audit_logs (actor_id, created_at);

-- =====================================================================
-- 4. Guard functions and triggers
-- =====================================================================

-- Keep updated_at current.
CREATE FUNCTION set_updated_at() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  NEW.updated_at := now();
  RETURN NEW;
END $$;
CREATE TRIGGER users_updated BEFORE UPDATE ON users FOR EACH ROW EXECUTE FUNCTION set_updated_at();
CREATE TRIGGER provider_profiles_updated BEFORE UPDATE ON provider_profiles FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Append-only tables: no update, no delete (BR-13).
CREATE FUNCTION reject_modification() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  RAISE EXCEPTION 'table % is append-only: % is not allowed', TG_TABLE_NAME, TG_OP USING ERRCODE = 'integrity_constraint_violation';
END $$;
CREATE TRIGGER ledger_entries_append_only BEFORE UPDATE OR DELETE ON ledger_entries FOR EACH ROW EXECUTE FUNCTION reject_modification();
CREATE TRIGGER payment_events_append_only BEFORE UPDATE OR DELETE ON payment_events FOR EACH ROW EXECUTE FUNCTION reject_modification();
CREATE TRIGGER booking_status_history_append_only BEFORE UPDATE OR DELETE ON booking_status_history FOR EACH ROW EXECUTE FUNCTION reject_modification();
CREATE TRIGGER audit_logs_append_only BEFORE UPDATE OR DELETE ON audit_logs FOR EACH ROW EXECUTE FUNCTION reject_modification();
CREATE TRIGGER quotation_line_items_append_only BEFORE UPDATE OR DELETE ON quotation_line_items FOR EACH ROW EXECUTE FUNCTION reject_modification();

-- BR-04: a quotation version keeps its price; only its status may change.
CREATE FUNCTION guard_quotation_version() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF TG_OP = 'DELETE' THEN
    RAISE EXCEPTION 'quotation versions cannot be deleted' USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  IF NEW.quotation_id IS DISTINCT FROM OLD.quotation_id
     OR NEW.version_no IS DISTINCT FROM OLD.version_no
     OR NEW.total IS DISTINCT FROM OLD.total
     OR NEW.valid_until IS DISTINCT FROM OLD.valid_until
     OR NEW.note IS DISTINCT FROM OLD.note
     OR NEW.supersedes_id IS DISTINCT FROM OLD.supersedes_id THEN
    RAISE EXCEPTION 'quotation version % is immutable; create a new version instead', OLD.id USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER quotation_versions_guard BEFORE UPDATE OR DELETE ON quotation_versions FOR EACH ROW EXECUTE FUNCTION guard_quotation_version();

-- BR-06: a version total must equal the sum of its lines, checked at commit.
CREATE FUNCTION check_version_total() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
  v_id uuid;
  v_sum numeric(12,2);
  v_total numeric(12,2);
BEGIN
  IF TG_TABLE_NAME = 'quotation_versions' THEN
    v_id := NEW.id;
  ELSE
    v_id := NEW.version_id;
  END IF;
  SELECT total INTO v_total FROM quotation_versions WHERE id = v_id;
  SELECT COALESCE(sum(amount), 0) INTO v_sum FROM quotation_line_items WHERE version_id = v_id;
  IF v_total IS DISTINCT FROM v_sum THEN
    RAISE EXCEPTION 'quotation version % total % does not match its lines %', v_id, v_total, v_sum USING ERRCODE = 'check_violation';
  END IF;
  RETURN NULL;
END $$;
CREATE CONSTRAINT TRIGGER quotation_versions_total AFTER INSERT ON quotation_versions
  DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION check_version_total();
CREATE CONSTRAINT TRIGGER quotation_lines_total AFTER INSERT ON quotation_line_items
  DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION check_version_total();

-- Booking rules: provider must be verified (BR-01); legal status moves; money must be in place.
CREATE FUNCTION booking_before_insert() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE v_status provider_status;
BEGIN
  SELECT status INTO v_status FROM provider_profiles WHERE user_id = NEW.provider_id;
  IF v_status IS DISTINCT FROM 'verified' THEN
    RAISE EXCEPTION 'provider % is not verified and cannot receive bookings', NEW.provider_id USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER bookings_provider_verified BEFORE INSERT ON bookings FOR EACH ROW EXECUTE FUNCTION booking_before_insert();

CREATE FUNCTION booking_before_update() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  NEW.updated_at := now();
  IF NEW.status IS DISTINCT FROM OLD.status THEN
    IF NOT EXISTS (SELECT 1 FROM booking_status_transitions
                   WHERE from_status = OLD.status AND to_status = NEW.status) THEN
      RAISE EXCEPTION 'illegal booking status change % -> %', OLD.status, NEW.status USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF NEW.status = 'payment_pending' AND NEW.total IS NULL THEN
      RAISE EXCEPTION 'a booking needs an agreed total before it can wait for payment' USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF NEW.status = 'paid' AND NOT EXISTS (SELECT 1 FROM payments WHERE booking_id = NEW.id AND status = 'succeeded') THEN
      RAISE EXCEPTION 'a booking cannot be paid without a succeeded payment' USING ERRCODE = 'integrity_constraint_violation';
    END IF;
  END IF;
  -- Every update bumps the version, so the application can detect lost updates (optimistic locking).
  NEW.row_version := OLD.row_version + 1;
  RETURN NEW;
END $$;
CREATE TRIGGER bookings_before_update BEFORE UPDATE ON bookings FOR EACH ROW EXECUTE FUNCTION booking_before_update();

-- Status history is written by the database, with the actor taken from the session setting app.user_id.
CREATE FUNCTION booking_status_log() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE v_actor uuid := nullif(current_setting('app.user_id', true), '')::uuid;
BEGIN
  IF TG_OP = 'INSERT' THEN
    INSERT INTO booking_status_history (booking_id, from_status, to_status, actor_id) VALUES (NEW.id, NULL, NEW.status, v_actor);
  ELSIF NEW.status IS DISTINCT FROM OLD.status THEN
    INSERT INTO booking_status_history (booking_id, from_status, to_status, actor_id) VALUES (NEW.id, OLD.status, NEW.status, v_actor);
  END IF;
  RETURN NULL;
END $$;
CREATE TRIGGER bookings_status_log AFTER INSERT OR UPDATE OF status ON bookings FOR EACH ROW EXECUTE FUNCTION booking_status_log();

-- A payment must match the agreed booking total.
CREATE FUNCTION payment_before_insert() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE v_total numeric(12,2);
BEGIN
  SELECT total INTO v_total FROM bookings WHERE id = NEW.booking_id;
  IF v_total IS NULL OR NEW.amount <> v_total THEN
    RAISE EXCEPTION 'payment amount % does not match the booking total %', NEW.amount, v_total USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER payments_amount_matches BEFORE INSERT ON payments FOR EACH ROW EXECUTE FUNCTION payment_before_insert();

-- BR-10: only the two parties of a conversation can write in it.
CREATE FUNCTION message_before_insert() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM conversations c WHERE c.id = NEW.conversation_id
                 AND NEW.sender_id IN (c.customer_id, c.provider_id)) THEN
    RAISE EXCEPTION 'sender % is not a participant of conversation %', NEW.sender_id, NEW.conversation_id USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER messages_participants BEFORE INSERT ON messages FOR EACH ROW EXECUTE FUNCTION message_before_insert();

-- A booking conversation must belong to the booking's own customer and provider.
CREATE FUNCTION conversation_check() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.booking_id IS NOT NULL AND NOT EXISTS (
       SELECT 1 FROM bookings b WHERE b.id = NEW.booking_id
       AND b.customer_id = NEW.customer_id AND b.provider_id = NEW.provider_id) THEN
    RAISE EXCEPTION 'conversation parties do not match booking %', NEW.booking_id USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER conversations_match_booking BEFORE INSERT OR UPDATE ON conversations FOR EACH ROW EXECUTE FUNCTION conversation_check();

-- BR-11: only the customer of a completed booking can review its provider.
CREATE FUNCTION review_before_insert() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM bookings b WHERE b.id = NEW.booking_id AND b.status = 'completed'
                 AND b.customer_id = NEW.customer_id AND b.provider_id = NEW.provider_id) THEN
    RAISE EXCEPTION 'only the customer of a completed booking can review it' USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER reviews_completed_only BEFORE INSERT ON reviews FOR EACH ROW EXECUTE FUNCTION review_before_insert();

-- Cached rating summary on the provider profile.
CREATE FUNCTION refresh_provider_rating() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE v_provider uuid := COALESCE(NEW.provider_id, OLD.provider_id);
BEGIN
  UPDATE provider_profiles p SET
    rating_count = s.n,
    rating_avg = COALESCE(round(s.avg_rating, 2), 0)
  FROM (SELECT count(*)::int AS n, avg(rating) AS avg_rating FROM reviews
        WHERE provider_id = v_provider AND NOT is_hidden) s
  WHERE p.user_id = v_provider;
  RETURN NULL;
END $$;
CREATE TRIGGER reviews_refresh_rating AFTER INSERT OR UPDATE OR DELETE ON reviews FOR EACH ROW EXECUTE FUNCTION refresh_provider_rating();

-- =====================================================================
-- 5. Roles and permissions
-- =====================================================================
DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'camcare_app') THEN
    CREATE ROLE camcare_app NOLOGIN;
  END IF;
END $$;
GRANT USAGE ON SCHEMA public TO camcare_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO camcare_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO camcare_app;
-- The application can never change or remove these records.
REVOKE UPDATE, DELETE ON ledger_entries, payment_events, booking_status_history, audit_logs, quotation_line_items FROM camcare_app;
REVOKE DELETE ON bookings, payments, refunds, payouts, quotations, quotation_versions, disputes, reviews FROM camcare_app;

-- =====================================================================
-- 6. Seed data
-- =====================================================================
INSERT INTO booking_status_transitions (from_status, to_status) VALUES
  ('requested', 'accepted'), ('requested', 'declined'), ('requested', 'expired'), ('requested', 'cancelled'),
  ('accepted', 'inspection_scheduled'), ('accepted', 'quoted'), ('accepted', 'payment_pending'),
  ('accepted', 'cancelled'), ('accepted', 'expired'),
  ('inspection_scheduled', 'quoted'), ('inspection_scheduled', 'cancelled'),
  ('quoted', 'payment_pending'), ('quoted', 'declined'), ('quoted', 'rejected'), ('quoted', 'expired'), ('quoted', 'cancelled'),
  ('payment_pending', 'paid'), ('payment_pending', 'expired'), ('payment_pending', 'cancelled'),
  ('paid', 'in_progress'), ('paid', 'cancelled'), ('paid', 'disputed'),
  ('in_progress', 'awaiting_confirmation'), ('in_progress', 'cancelled'), ('in_progress', 'disputed'),
  ('awaiting_confirmation', 'completed'), ('awaiting_confirmation', 'disputed'),
  ('completed', 'disputed'),
  ('disputed', 'refunded'), ('disputed', 'completed'), ('disputed', 'cancelled'),
  ('cancelled', 'refunded');

INSERT INTO commission_rules (scope, scope_id, rate_percent, effective_from) VALUES ('global', NULL, 12.00, now());

WITH c AS (
  INSERT INTO categories (name_en, default_booking_type, sort_order) VALUES
    ('AC repair and service', 'quote_based', 1),
    ('Plumbing',              'quote_based', 2),
    ('Electrical',            'quote_based', 3),
    ('Home cleaning',         'fixed_price', 4)
  RETURNING id
)
INSERT INTO category_document_rules (category_id, doc_type, is_required)
SELECT id, d, true FROM c, (VALUES ('national_id'), ('certificate_or_reference')) AS t(d);
