-- Ejecutar en la principal después de crear ambas tablas y el rol almacen_lector.
-- Los permisos se replican con los cambios de PostgreSQL.
GRANT SELECT ON TABLE almacen.entrega_prevista, almacen.entrega_prevista_detalle TO almacen_lector;
