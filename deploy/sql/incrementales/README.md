# Migraciones incrementales posteriores a la entrega de diciembre

La migración de partida es `20261228020037_AddOrderAssignee`, aplicada en producción durante la entrega documentada. El manifiesto comienza vacío: no hay SQL nuevo para aplicar. El candidato histórico de 12 a 16 migraciones no se modifica ni se vuelve a aplicar por este inventario.

## Preparar un cambio

1. Generar y revisar un SQL incremental para la estructura que ya existe; no copiar datos locales ni incluir credenciales. Revisar bloqueos, compatibilidad, permisos, efectos de claves foráneas y condiciones de ejecución. Cambios destructivos o traslado de datos requieren un procedimiento y autorización específicos.
2. Guardarlo en este directorio como `<identificador-EF>.sql`, con identificador cronológico de 14 dígitos seguido de `_Nombre`, posterior a la última entrada. Registrar `id`, `file` y `sha256` en `manifest.json`, en orden. El SQL debe registrar exactamente su identificador en el historial EF.
3. Ejecutar `python3 deploy/ci/verify_migration_manifest.py deploy/sql/incrementales` y las pruebas de la API. El CI reconstruye una base efímera con datos ficticios, verifica el candidato histórico y aplica los SQL registrados en orden. Rechaza huellas incorrectas, archivos SQL sin registrar y cambios inesperados en el historial o los datos de prueba.
4. Revisar el artefacto de SQL producido por una ejecución aprobada, su revisión de origen y sus huellas. Ensayar además el SQL exacto contra una copia reciente aislada y representativa, con respaldo verificable y validación funcional. El CI no usa información ni secretos de producción.
5. La aplicación en producción requiere un proceso separado, ejecutado manualmente y autorizado para la versión y el destino, con respaldo restaurable, verificaciones de historial/esquema y plan de reversión que preserve escrituras. **Los workflows actuales no aplican SQL a producción.**

El manifiesto y sus huellas detectan cambios accidentales o inconsistencias; un cambio deliberado podría modificar ambos. No son una firma, no sustituyen la revisión del SQL y no demuestran por sí solos que una migración sea segura o no destructiva.
