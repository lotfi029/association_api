CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260919141552_InitialShared') THEN
        IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'shared') THEN
            CREATE SCHEMA shared;
        END IF;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260919141552_InitialShared') THEN
    CREATE TABLE shared.audit_logs (
        id uuid NOT NULL,
        user_id character varying(450),
        user_email character varying(256),
        ip_address character varying(64),
        user_agent text,
        action integer NOT NULL,
        entity_name character varying(128) NOT NULL,
        entity_id character varying(256),
        old_values jsonb,
        new_values jsonb,
        changed_columns jsonb,
        module character varying(64),
        timestamp timestamp with time zone NOT NULL,
        request_path character varying(512),
        request_method character varying(16),
        CONSTRAINT "PK_audit_logs" PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260919141552_InitialShared') THEN
    CREATE TABLE shared.inbox_messages (
        event_id uuid NOT NULL,
        handler_name character varying(256) NOT NULL,
        processed_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_inbox_messages" PRIMARY KEY (event_id, handler_name)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260919141552_InitialShared') THEN
    CREATE TABLE shared.outbox_messages (
        id uuid NOT NULL,
        type text NOT NULL,
        content jsonb NOT NULL,
        occurred_utc timestamp with time zone NOT NULL,
        processed_utc timestamp with time zone,
        attempts integer NOT NULL DEFAULT 0,
        error text,
        CONSTRAINT "PK_outbox_messages" PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260919141552_InitialShared') THEN
    CREATE INDEX ix_audit_logs_entity ON shared.audit_logs (entity_name, entity_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260919141552_InitialShared') THEN
    CREATE INDEX ix_audit_logs_timestamp ON shared.audit_logs (timestamp DESC);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260919141552_InitialShared') THEN
    CREATE INDEX ix_audit_logs_user_timestamp ON shared.audit_logs (user_id, timestamp DESC);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260919141552_InitialShared') THEN
    CREATE INDEX ix_outbox_messages_unprocessed ON shared.outbox_messages (occurred_utc) WHERE processed_utc IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260919141552_InitialShared') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260919141552_InitialShared', '10.0.11');
    END IF;
END $EF$;
COMMIT;

