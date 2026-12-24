-- A customer can give their KHQR (read from a photo) for refunds, so staff scan it instead of typing the number.
-- Encrypted like the number; NULL when the account was typed in.
-- Safe to run more than once: psql -v ON_ERROR_STOP=1 -f 016_refund_khqr.sql
ALTER TABLE refund_accounts ADD COLUMN IF NOT EXISTS protected_khqr text;
