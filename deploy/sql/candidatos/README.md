# Candidato incremental: combinador y pedidos

**Estado: ensayo local; no aprobado ni habilitado para producción.** El archivo `20261228-incremental-copia-12.sql` se generó desde las migraciones EF locales con herramienta 10.0.4, tomando como referencia la copia local `amas_pruebas` con 12 migraciones. SHA-256: `4ec4aae9c85e7a7b5b469d9a70500b391ba6762dfe35ab3b66fc383a2eaad401`.

En una única transacción, agrega las tablas, índices, restricciones y columnas de las cuatro migraciones pendientes en esa copia. No carga los productos, empaques, clientes, pedidos o movimientos de la base de desarrollo. La migración de galería copia referencias de imágenes desde opciones ya existentes a una tabla nueva; las opciones de combinador se configuran por separado en el entorno destino. No contiene instrucciones autónomas DROP, TRUNCATE, UPDATE o DELETE; las cláusulas ON DELETE de las claves foráneas son reglas futuras que requieren revisión. No ejecutar `Down` para revertir.

El script bloquea el historial de migraciones mientras corre y espera hasta cinco segundos para adquirir bloqueos. Rechaza un historial diferente de los 12 registros base o de los 16 completos y detecta ciertos estados parciales. En el estado completo comprueba la presencia de tablas, columnas, índices y restricciones esperadas. Las guardas no sustituyen la comparación completa de tipos, definiciones, permisos, datos ni la identificación independiente del destino.

## Ensayos realizados

Se generó un respaldo privado de la copia local, se verificó su catálogo y se restauró en PostgreSQL 17 sin red, en almacenamiento temporal, con `--no-owner --no-acl`. La versión final del candidato se aplicó dos veces: las huellas y conteos de las 24 tablas anteriores y sus secuencias coincidieron antes y después; el esquema de tablas, columnas, restricciones, índices, secuencias, triggers y firmas de rutinas coincidió con la base local actualizada. El clon partió sin opciones de combinador y terminó sin opciones. Se comprobó que el candidato rechaza un esquema parcialmente actualizado y un historial inesperado. El ensayo no prueba permisos ni propietarios productivos, porque la restauración los omitió; no valida archivos multimedia ni integraciones.

El workflow local es solo CI. En PostgreSQL efímero inicializa el esquema anterior, carga datos ficticios, ejecuta el candidato dos veces y comprueba la conservación de un pedido y cliente ficticios, ausencia de opciones precargadas y 16 migraciones. Después ejecuta la suite de la API. La reproducción local pasó 77 pruebas. La ejecución real en GitHub y sus configuraciones de protección todavía deben verificarse; no se envió el workflow ni se modificó el repositorio remoto.

## Condiciones antes de una entrega

- Confirmar la identidad, fecha y estado efectivo de producción por el procedimiento autorizado. La copia local no demuestra que producción no haya cambiado.
- Identificar y bloquear los workflows remotos antiguos y verificar protección de ramas, entorno, revisores y configuración; el workflow de `staging` observado despliega y el de `main` contempla migraciones automáticas por defecto. No hacer push a esas ramas mientras permanezca ese riesgo.
- Revisar el SQL exacto y su checksum contra el historial y esquema reales, privilegios de las nuevas tablas, lock y tiempos de ejecución, rutas de imágenes, integraciones, versiones antiguas de API y frontend, backup recuperable y una reversión que preserve los datos nuevos.
- El esquema no transporta los registros de trabajo creados localmente. Si se decide trasladar alguno, requiere identificación, deduplicación y revisión independientes.
- Aplicación en producción solo mediante un proceso separado, con destino y SQL verificados, aprobación y responsable; el workflow de CI no ejecuta cambios en producción.
