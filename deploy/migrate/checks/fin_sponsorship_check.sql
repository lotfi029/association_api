-- fin_sponsorship_check.sql - RETIRED (SPN-REMOVE, 2026-12-01).
-- The old Finance sponsorships (installments, allocations, monthly credits) and the SE programs were removed with
-- migration SpnRemoveOldSponsorships: their tables no longer exist. The new sponsorship engine lives in the spn schema
-- (Beneficiaries) and posts its money as ordinary Finance documents, which fin_balance_check.sql already covers.
-- Kept as an empty check (0 rows) so every caller - checks.sh in the migrate image or an older copy in /opt/ams,
-- finlib.assertConsistent - keeps working unchanged.
SELECT 'never' WHERE false;
