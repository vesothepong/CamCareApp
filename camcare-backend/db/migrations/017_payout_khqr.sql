-- A provider can give their KHQR (read from a photo) for payouts, so staff scan it with the amount already filled in.
-- Encrypted like the number; NULL when the account was typed in.
-- Safe to run more than once: psql -v ON_ERROR_STOP=1 -f 017_payout_khqr.sql
ALTER TABLE payout_accounts ADD COLUMN IF NOT EXISTS protected_khqr text;
