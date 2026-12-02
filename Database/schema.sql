BEGIN;
SELECT pg_advisory_xact_lock(574821937);
CREATE SCHEMA IF NOT EXISTS finereader;
CREATE TABLE IF NOT EXISTS finereader.schema_version(id integer PRIMARY KEY CHECK(id=1), version integer NOT NULL);
INSERT INTO finereader.schema_version VALUES(1,1) ON CONFLICT DO NOTHING;
DO $$ BEGIN IF (SELECT version FROM finereader.schema_version WHERE id=1)<>1 THEN
 RAISE EXCEPTION 'Unsupported FineReader schema version'; END IF; END $$;
CREATE TABLE IF NOT EXISTS finereader.counter(id integer PRIMARY KEY CHECK(id=1), last_number bigint NOT NULL CHECK(last_number BETWEEN 0 AND 99999999999));
INSERT INTO finereader.counter VALUES(1,0) ON CONFLICT DO NOTHING;
CREATE TABLE IF NOT EXISTS finereader.vehicles(
 number text PRIMARY KEY, owner text NOT NULL DEFAULT '', version bigint NOT NULL DEFAULT 1,
 updated_at timestamptz NOT NULL DEFAULT clock_timestamp());
CREATE TABLE IF NOT EXISTS finereader.documents(
 id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY, sha256 text NOT NULL UNIQUE,
 file_name text NOT NULL, original_pdf bytea NOT NULL, created_at timestamptz NOT NULL DEFAULT clock_timestamp());
CREATE TABLE IF NOT EXISTS finereader.fines(
 fine_number text PRIMARY KEY, vehicle_number text NOT NULL REFERENCES finereader.vehicles(number),
 document_id bigint NOT NULL REFERENCES finereader.documents(id), page_number integer NOT NULL CHECK(page_number>0),
 violation_date date NOT NULL, resolution_date date, amount numeric(14,2) NOT NULL CHECK(amount>0),
 stamp_number bigint NOT NULL UNIQUE CHECK(stamp_number BETWEEN 1 AND 99999999999),
 stamp_created_at timestamptz NOT NULL, stamped_pdf bytea NOT NULL,
 is_paid boolean NOT NULL DEFAULT false, version bigint NOT NULL DEFAULT 1,
 updated_at timestamptz NOT NULL DEFAULT clock_timestamp());
CREATE INDEX IF NOT EXISTS fines_vehicle_idx ON finereader.fines(vehicle_number);
CREATE TABLE IF NOT EXISTS finereader.audit(
 id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY, changed_at timestamptz NOT NULL DEFAULT clock_timestamp(),
 actor text NOT NULL, client text NOT NULL, entity text NOT NULL, record_key text NOT NULL,
 action text NOT NULL, before_value jsonb, after_value jsonb);
CREATE OR REPLACE FUNCTION finereader.audit_changes() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER
 SET search_path = pg_catalog, finereader AS $$
BEGIN
 IF TG_TABLE_NAME='fines' THEN
   INSERT INTO finereader.audit(actor,client,entity,record_key,action,before_value,after_value)
   VALUES(session_user,current_setting('application_name'),'fine',NEW.fine_number,TG_OP,
    CASE WHEN TG_OP='UPDATE' THEN jsonb_build_object('paid',OLD.is_paid,'version',OLD.version) END,
    jsonb_build_object('paid',NEW.is_paid,'stamp_number',NEW.stamp_number,'version',NEW.version));
 ELSE
   INSERT INTO finereader.audit(actor,client,entity,record_key,action,before_value,after_value)
   VALUES(session_user,current_setting('application_name'),'vehicle',NEW.number,TG_OP,
    CASE WHEN TG_OP='UPDATE' THEN jsonb_build_object('owner',OLD.owner,'version',OLD.version) END,
    jsonb_build_object('owner',NEW.owner,'version',NEW.version));
 END IF;
 RETURN NEW;
END $$;
DO $$ BEGIN
 IF NOT EXISTS(SELECT 1 FROM pg_trigger WHERE tgname='fr_fine_audit' AND tgrelid='finereader.fines'::regclass) THEN
 CREATE TRIGGER fr_fine_audit AFTER INSERT OR UPDATE ON finereader.fines FOR EACH ROW EXECUTE FUNCTION finereader.audit_changes(); END IF;
 IF NOT EXISTS(SELECT 1 FROM pg_trigger WHERE tgname='fr_vehicle_audit' AND tgrelid='finereader.vehicles'::regclass) THEN
 CREATE TRIGGER fr_vehicle_audit AFTER INSERT OR UPDATE ON finereader.vehicles FOR EACH ROW EXECUTE FUNCTION finereader.audit_changes(); END IF;
END $$;
DO $$ BEGIN IF NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname='finereader_operator') THEN CREATE ROLE finereader_operator NOLOGIN; END IF; END $$;
GRANT USAGE ON SCHEMA finereader TO finereader_operator;
GRANT SELECT ON ALL TABLES IN SCHEMA finereader TO finereader_operator;
GRANT INSERT ON finereader.documents,finereader.vehicles,finereader.fines TO finereader_operator;
GRANT UPDATE(last_number) ON finereader.counter TO finereader_operator;
GRANT UPDATE(is_paid,version,updated_at) ON finereader.fines TO finereader_operator;
GRANT UPDATE(owner,version,updated_at) ON finereader.vehicles TO finereader_operator;
GRANT USAGE,SELECT ON ALL SEQUENCES IN SCHEMA finereader TO finereader_operator;
COMMIT;
