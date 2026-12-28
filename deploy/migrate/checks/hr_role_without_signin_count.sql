-- association_docs#262: how many people the API lets hold a role although sign-in was never granted to them.
--   "Never had sign-in" is an empty SecurityStamp. Before #262 four things filled it without sign-in being granted: an exception
--   that ended, a status change, becoming (or no longer being) a department manager, and a password reset. Since #262 none does.
-- Always two rows of numbers, no names:
--   no password was ever set  - certain: granting sign-in always sets a password, and nothing takes it away for good
--   a password, never granted - it came from a reset, as far as the audit log knows: no row of it gives the person sign-in
--   people = how many are marked; with_a_role = how many of them hold one now.
-- Read-only, and right before and after #262 is deployed. After it nobody new is marked. The owner decides whether to correct them:
--   docker compose exec -T db psql -U postgres -d ams_modular -v ON_ERROR_STOP=1 < hr_role_without_signin_count.sql
WITH marked AS (
  SELECT u."Id",
         CASE WHEN u."PasswordHash" IS NULL THEN 'no password was ever set' ELSE 'a password, never granted' END AS kind
  FROM hr."AspNetUsers" u
  WHERE u."SecurityStamp" IS NOT NULL
    AND NOT u."HasSystemAccess"
    AND (u."PasswordHash" IS NULL
         OR NOT EXISTS (
           SELECT 1 FROM shared.audit_logs a
           WHERE a.entity_name = 'Employee' AND a.entity_id = u."Id"::text AND a.new_values ->> 'HasSystemAccess' = 'true'))
)
SELECT k.kind,
       count(m."Id") AS people,
       count(m."Id") FILTER (WHERE EXISTS (SELECT 1 FROM hr."AspNetUserRoles" r WHERE r."UserId" = m."Id")) AS with_a_role
FROM (VALUES (1, 'no password was ever set'), (2, 'a password, never granted')) AS k (place, kind)
LEFT JOIN marked m ON m.kind = k.kind
GROUP BY k.place, k.kind
ORDER BY k.place;
