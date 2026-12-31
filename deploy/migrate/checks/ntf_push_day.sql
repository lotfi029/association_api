-- How web push went in the last day, as one line of text for whoever deploys (association_docs#311): a wrong key does not stay hidden.
-- deploy/checks.sh and scripts/kproof/stack/stack.sh print it. It is no check: it never fails a deploy. psql only (\gset, \if).
SELECT to_regclass('ntf."Pushes"') IS NOT NULL AS has_pushes \gset
\if :has_pushes
SELECT CASE
    WHEN sent + refused + gone = 0 THEN 'web push in the last day: nothing was sent (as it is while push is off)'
    ELSE format('web push in the last day: %s sent, %s refused or given up, %s for a device that is gone', sent, refused, gone)
      || CASE WHEN refused > 0 THEN ' - the reasons are in the log of the API: "The push server"' ELSE '' END
  END
FROM (
  -- "End": 1 sent, 2 failed, 4 device gone. 3 was not sent on purpose.
  SELECT count(*) FILTER (WHERE "End" = 1) AS sent, count(*) FILTER (WHERE "End" = 2) AS refused, count(*) FILTER (WHERE "End" = 4) AS gone
  FROM ntf."Pushes" WHERE "EndedAtUtc" > now() - interval '1 day'
) AS day;
\else
\echo 'web push in the last day: this database does not have it yet'
\endif
