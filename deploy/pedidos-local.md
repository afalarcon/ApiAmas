# Pedidos y clientes: revisión y puesta en marcha

## Alcance actual

El módulo permite buscar, crear y actualizar clientes; crear y editar borradores de pedido; consultar pedidos anteriores; seguir fechas; avanzar estados; y registrar salidas de inventario al confirmar. Una cancelación posterior a la confirmación obliga a escoger explícitamente si los artículos vuelven o no a estar disponibles. Los conceptos sin referencia de inventario no generan movimientos. El cambio de fecha y el historial de estados quedan asociados al actor autenticado. El responsable asignado es independiente del actor y puede seleccionarse entre usuarios activos o modificarse desde el detalle de un pedido abierto; los pedidos existentes quedan sin asignar hasta que se indique uno. Los pedidos anteriores sin origen se presentan en consulta y no se transforman ni se contabilizan en las alertas del flujo nuevo.

La lectura y escritura están limitadas a `admin.full_access` en esta primera versión. `Manual`, `WhatsApp`, `Instagram`, `Telegram` y `Otro` son etiquetas de origen; no hay mensajería conectada ni envío automático. No se admiten reservas, pago, hora de entrega, recetas de insumos ni edición de líneas después de confirmar. Para estas funciones se requiere definir reglas de negocio antes de implementarlas.

La creación usa un identificador de pedido elegido por el cliente: volver a enviar el mismo identificador no crea otra orden. Los cambios de estado repetidos no aplican una segunda salida o devolución, y las escrituras obsoletas se rechazan. Un integrador externo aún necesitará credenciales y permisos propios, identificación verificable del canal y estrategia de reintentos/idempotencia y observabilidad revisada antes de habilitarlo. La prevención de clientes duplicados compara teléfono o correo exactos y no impide todos los duplicados concurrentes ni formatos distintos del mismo teléfono.

## Migración y datos

La migración `20261227184835_AddOrderManagement` añade columnas anulables a `core.orders`, tablas de líneas e historial e índices. No modifica registros antiguos. El SQL incremental `sql/20261227-order-management.sql` se generó desde `20261222231732_CombinationOptionImages`; solo debe considerarse si el historial real y esquema coinciden con esa base. El archivo contiene claves foráneas `ON DELETE`; estas son reglas de referencia, no borrados ejecutados por la migración. La operación `Down` generada elimina las tablas y columnas nuevas, por lo que no es un procedimiento seguro de recuperación con datos y no debe ejecutarse automáticamente.

Antes de cualquier aplicación a una base real: identificar de forma independiente el destino e historial de migraciones; respaldar y probar restauración en otra instancia; revisar el SQL y dependencias; ensayar en staging o copia; coordinar versiones de API y frontend; aplicar el script revisado mediante el procedimiento manual del equipo; comprobar datos, clientes, inventario, autorización, creación y confirmación. Nunca activar migraciones automáticas en producción. Para retroceder después de registrar pedidos, acordar un plan de recuperación que preserve la nueva información; no usar `Down` como atajo.

La migración se probó en una base PostgreSQL temporal vacía y en otra con un cliente y pedido ficticios del esquema anterior. Las pruebas de API comprobaron existencias insuficientes, doble confirmación, confirmaciones simultáneas, cancelación con y sin reintegro, versiones obsoletas y datos históricos. La migración también se aplicó a la base local Docker `amas_combinaciones`, después de verificar un respaldo y ensayar su restauración en una base separada. No se aplicó en producción.

La migración `20261228020037_AddOrderAssignee` agrega una referencia opcional al usuario responsable, sin asignar ni modificar pedidos existentes. Se respaldó la base local y se ensayó la restauración y migración en `amas_responsable_ensayo_20261227` antes de aplicarla a `amas_combinaciones`. Su operación `Down` elimina la columna y no debe utilizarse como recuperación automática.

## Límites de operación

Las métricas y el listado se cargan completos en el navegador; antes de manejar grandes volúmenes hacen falta paginación y filtros del lado del servidor. La vista de inventario puede tener caché; la API vuelve a consultar y validar existencias al confirmar. La demostración local utiliza datos y autenticación ficticios y no sirve como respaldo ni entorno productivo.

## Estado local de revisión

El acceso `localhost:4302` usa temporalmente un proxy local conectado a `amas-api-responsable-local` en el puerto 8099, con artefactos en `/private/tmp/amas-responsable-api-publish`. Se creó una nueva clave de sesión local, por lo que las sesiones anteriores necesitan iniciar sesión de nuevo. La instancia anterior permanece en el puerto 8098. Estos son procesos de desarrollo temporales, no un despliegue persistente; tras reiniciar Docker o limpiar temporales hay que volver a configurar el entorno local de manera controlada.

Los respaldos de la base local anteriores al cambio, su comprobación SHA-256 y el SQL aplicado están en `respaldo-api-pedidos-20261227` en la raíz del espacio de trabajo. La restauración se ensayó en `amas_pedidos_ensayo_20261227`, no en la base original. Los archivos de respaldo incluyen información de la base y deben mantenerse con acceso restringido. No se debe restaurar la copia anterior sobre una base que haya recibido nuevos datos; primero hay que preservar y reconciliar esos cambios.

Los respaldos previos a la asignación de responsables, el SQL aplicado y el catálogo de la copia se encuentran en `respaldo-responsables-pedidos-20261227`. La restauración se ensayó en una base separada. Las copias contienen datos privados y deben mantenerse con acceso restringido.
