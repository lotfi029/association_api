-- DEPLOY-API: the app role, created before any migration runs. Idempotent: safe on every deploy.
-- Run by run.sh as the migrator (the POSTGRES_USER superuser) with  -v app_password=<DB_APP_PASSWORD>.
--
-- ams_app is a plain LOGIN role: no superuser, no CREATEDB/CREATEROLE, no replication, no RLS bypass. It owns nothing,
-- so it can read and write rows but never CREATE/ALTER/DROP an object (DDL needs ownership or CREATE on a schema,
-- and it gets neither). 99-grants.sql (after the migrations) grants schema USAGE and row privileges on what exists.

SELECT format('CREATE ROLE ams_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS PASSWORD %L',
              :'app_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'ams_app')
\gexec

-- Every run: the password follows DB_APP_PASSWORD (rotation = change .env, redeploy), and the attributes are re-asserted.
ALTER ROLE ams_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS PASSWORD :'app_password';

SELECT format('GRANT CONNECT ON DATABASE %I TO ams_app', current_database())
\gexec
-- No temporary tables and no objects in public for anyone but the owner (PG15+ already denies CREATE on public).
SELECT format('REVOKE TEMPORARY ON DATABASE %I FROM PUBLIC', current_database())
\gexec
REVOKE CREATE ON SCHEMA public FROM PUBLIC;

-- Objects the migrator creates from now on (this and every later migration, in any schema - global defaults, so they
-- apply before a new module's schema even exists) are usable by ams_app without a manual GRANT.
SELECT format('ALTER DEFAULT PRIVILEGES FOR ROLE %I GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO ams_app', current_user)
\gexec
SELECT format('ALTER DEFAULT PRIVILEGES FOR ROLE %I GRANT USAGE, SELECT, UPDATE ON SEQUENCES TO ams_app', current_user)
\gexec
SELECT format('ALTER DEFAULT PRIVILEGES FOR ROLE %I GRANT EXECUTE ON FUNCTIONS TO ams_app', current_user)
\gexec
