\getenv lector_password ALMACEN_LECTOR_PASSWORD
\getenv escritor_password ALMACEN_ESCRITOR_PASSWORD
\getenv replica_password ALMACEN_REPLICA_PASSWORD

CREATE ROLE almacen_lector LOGIN PASSWORD :'lector_password';
CREATE ROLE almacen_escritor LOGIN PASSWORD :'escritor_password';
CREATE ROLE replicador LOGIN REPLICATION PASSWORD :'replica_password';

GRANT CONNECT ON DATABASE hsp_almacen TO almacen_lector, almacen_escritor;
GRANT USAGE ON SCHEMA almacen TO almacen_lector, almacen_escritor;
GRANT SELECT ON ALL TABLES IN SCHEMA almacen TO almacen_lector;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA almacen TO almacen_escritor;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA almacen TO almacen_escritor;

ALTER ROLE almacen_lector IN DATABASE hsp_almacen SET search_path TO almacen, public;
ALTER ROLE almacen_escritor IN DATABASE hsp_almacen SET search_path TO almacen, public;
COMMIT;
