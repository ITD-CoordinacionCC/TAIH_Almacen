\getenv control CU43_CONTROL
\getenv incidente CU43_INCIDENTE
\getenv corte CU43_CORTE
\getenv inicio CU43_INICIO
\getenv rpo CU43_RPO
\getenv rto CU43_RTO
\getenv hash CU43_HASH
\getenv duracion CU43_DURACION
BEGIN;
CREATE SCHEMA recuperacion;
CREATE TABLE recuperacion.expediente (
    unico boolean PRIMARY KEY DEFAULT true CHECK(unico), incidente text NOT NULL, hash text NOT NULL,
    corte timestamptz NOT NULL, inicio timestamptz NOT NULL, objetivo_rpo integer NOT NULL,
    objetivo_rto integer NOT NULL, segundos_restauracion numeric NOT NULL
);
INSERT INTO recuperacion.expediente(incidente,hash,corte,inicio,objetivo_rpo,objetivo_rto,segundos_restauracion)
    VALUES(:'incidente',:'hash',:'corte',:'inicio',:'rpo',:'rto',:'duracion');
CREATE TABLE recuperacion.control (
    tipo text CHECK(tipo IN ('RECEPCION','SALIDA','CONTINGENCIA','APERTURA','REABASTO',
        'MANTENIMIENTO','PRESTAMO_EQUIPO','REVISION_EQUIPO')),
    folio text CHECK(length(trim(folio))>0), PRIMARY KEY(tipo,folio)
);
INSERT INTO recuperacion.control SELECT tipo,folio FROM jsonb_to_recordset(:'control'::jsonb) x(tipo text,folio text);
CREATE TABLE recuperacion.revision (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY, fecha timestamptz DEFAULT clock_timestamp(),
    operador text NOT NULL DEFAULT session_user, informe jsonb NOT NULL
);
COMMIT;
