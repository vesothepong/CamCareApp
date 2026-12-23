-- Where a customer wants refunds sent: one bank or wallet account per customer, the number encrypted like payout accounts.
-- A sent refund keeps a short, masked note of where it went ("ABA •••• 6789"), also after the account changes or is erased.
-- Safe to run more than once: psql -v ON_ERROR_STOP=1 -f 015_refund_accounts.sql
BEGIN;

CREATE TABLE IF NOT EXISTS refund_accounts (
  customer_id   uuid PRIMARY KEY REFERENCES customer_profiles (user_id),
  bank_name     varchar(60) NOT NULL,
  account_name  varchar(150) NOT NULL,
  protected_ref text NOT NULL,   -- encrypted, never logged
  updated_at    timestamptz NOT NULL DEFAULT now()
);

GRANT SELECT, INSERT, UPDATE, DELETE ON refund_accounts TO camcare_app;

ALTER TABLE refunds ADD COLUMN IF NOT EXISTS sent_to varchar(120);

COMMIT;
