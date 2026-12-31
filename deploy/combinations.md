# Combinador: despliegue incremental y riesgos

Fecha: 2026-10-26. Implementación validada en entorno local aislado. No se aplicaron cambios en producción ni se ejecutó un despliegue.

## Compatibilidad y datos

La entrega agrega `core.combination_options`, con opciones de producto y empaque. Una opción de producto se vincula a un producto existente mediante un FK y un índice único. No altera tablas ni imágenes existentes, inventario, precios o el webhook.

La imagen individual se guarda mediante `IImageStorage` en un directorio propio `combinations/{id}`. La opción solo referencia la copia preparada para el combinador. Si el proceso existente elimina un producto, su configuración dependiente se elimina por FK; ocultar una opción nunca elimina el producto ni sus fotos.

Requiere el esquema base existente hasta `20260623004815_AlignContactRequestNumberIdentity`. El SQL forward de esta entrega es `sql/20261027-combination-options.sql`; la nueva migración es `20261027011238_AddCombinationOptions`. No aplicar si el historial o esquema del destino difieren sin revisar primero la discrepancia.

## Procedimiento antes de producción

1. Revisar el SQL y el historial de migraciones del destino. El script crea una tabla, dos índices e incorpora el historial; no incluye eliminación de datos ni cambios de tablas existentes. Su repetición usa el historial EF para omitir la migración ya aplicada; esto no sustituye una comprobación de deriva del esquema.
2. Probar el script en staging o una copia autorizada del esquema real, verificar permisos de creación/FK y disponer de backup verificado de BD y medios según el procedimiento operativo del entorno.
3. Obtener aprobación para aplicar manualmente el SQL revisado. No usar `dotnet ef database update` contra producción. Verificar en GitHub que el despliegue automático esté bloqueado y RUN_API_MIGRATIONS=false antes de cualquier push a staging.
4. Aplicar el SQL con una conexión identificada y autorizada; comprobar tabla, índices e historial. No se proporciona una conexión productiva en esta guía.
5. Desplegar API y front compatibles después del SQL. Verificar que el almacenamiento configurado para medios conserva archivos entre despliegues y que `/media` o el proveedor de almacenamiento sirve las nuevas imágenes. No se cambió ese proveedor ni su configuración de infraestructura.
6. Validar autenticación, permisos, catálogo, fotos originales, usuarios y funciones anteriores. En **Administrador → Combinador**, publicar contenido revisado y verificar que se muestra en el sitio público.

La API anterior puede convivir con la tabla adicional. Desplegar esta API sin la tabla hará fallar los nuevos endpoints. El front nuevo requiere la API nueva; no se sustituye un fallo por contenido ficticio.

## API y permisos

- Público: `GET /api/v1/combinations/options?kind=product&page=1&pageSize=12`. Para empaques: `kind=packaging&packagingType=caja|bolsa|acetato`.
- Administración: `GET /api/v1/combinations/admin/options?kind=product|packaging&page=1&pageSize=12`, con `content.read` o `admin.full_access`.
- Guardado multipart: `POST /api/v1/combinations/admin/options` y `PUT /api/v1/combinations/admin/options/{id}`, con `content.update` o `admin.full_access`. Las actualizaciones incluyen `revision`; conflicto devuelve 409.
- Página máxima 10000; tamaño entre 1 y 48. El front usa 12 y evita cargas simultáneas de la misma página.
- Archivo máximo 2 MB; hasta 8 fotos de producto por opción, solicitud multipart máxima 16 MiB + 64 KiB. PNG/JPEG/WebP con firma y MIME coincidentes; no SVG. El administrador prepara la imagen a máximo 600 px antes del envío.

También se admite `DELETE /api/v1/combinations/admin/options/{id}?revision={revision}` con `content.update` o `admin.full_access`. Retira únicamente la configuración del combinador, conservando el producto comercial y los archivos. La interfaz exige confirmación. Una revisión obsoleta devuelve 409 y una opción inexistente 404.

La lista administrativa ofrece acciones directas de Activar/Inactivar usando la revisión guardada. No hay generación de imágenes finales ni webhook en estos endpoints. No se requiere una migración adicional para estas acciones.

## Riesgos y límites conocidos

- **Contenido inicial:** la tabla comienza vacía. AMAS debe preparar fotos individuales y publicar opciones; una foto compuesta no se convierte automáticamente en componentes. El fondo transparente es una recomendación editorial, no una separación automática.
- **Archivos retenidos:** eliminar una configuración, cambiar una foto, usar icono después de imagen o un fallo de concurrencia posterior a almacenar puede dejar copias sin referencia. `IImageStorage` no dispone de borrado; se preservan los archivos para evitar eliminación accidental. Prever seguimiento de espacio y futura limpieza revisada. Los medios publicados se sirven mediante el mecanismo público existente: ocultar una opción la retira de la biblioteca, pero no revoca una URL ya conocida.
- **Consistencia de lectura:** la paginación por orden/ID no es una instantánea. Si administración modifica la biblioteca mientras un cliente navega puede requerirse recarga. El cliente elimina duplicados y conserva sus selecciones; antes de cotizar habrá que revalidar disponibilidad en servidor.
- **Carga:** imágenes con lazy loading, copias reducidas e iconos CSS; no se agregaron bibliotecas pesadas. La lista acumula las opciones que el usuario visita y no tiene virtualización. Para bibliotecas de miles de opciones convendrá evaluar virtualización y búsqueda con mediciones reales.
- **Comercial:** seleccionar no reserva stock ni valida dimensiones, encaje, cantidades o precio. La visualización dentro del empaque y la cotización están fuera de esta fase.
- **Tipos:** las presentaciones se administran libremente dentro de caja, bolsa y acetato. Agregar categorías de empaque o nuevos dibujos de icono requiere ampliar sus listas en front y API.
- **Archivo malformado:** la API limita tamaño y comprueba firma/MIME; no realiza decodificación completa ni garantiza el contenido visual. La interfaz administrativa sí decodifica y vuelve a codificar; el sitio muestra un reemplazo si el archivo no se puede visualizar.

## Reversión

Revertir a las versiones anteriores de API/front si es necesario, conservando tabla y medios añadidos. No ejecutar el `Down` de EF contra producción: elimina la nueva tabla y sus configuraciones. La reversión de aplicación no requiere tocar registros de catálogo ni restaurar una base completa.

## Evidencia local

- Suite backend: 20 pruebas aprobadas, incluidas permisos, publicación, revisiones, filtros, carga inválida y preservación del catálogo.
- Suite front de esta fase: 20 pruebas aprobadas.
- PostgreSQL 17 aislado: esquema base, registros sintéticos previos y aplicación del SQL nuevo dos veces; datos de producto y foto original idénticos antes/después, restricción única comprobada y un único registro de historial nuevo.
- Recorrido Chrome con API/EF/Npgsql reales y almacenamiento temporal: foto publicada, empaques con icono e imagen, scroll de 12 a 14 productos y selección conservada; sin errores JS/API ni acceso a hosts productivos. Foto de prueba normalizada: WebP, 29894 bytes. Se verificó el resumen en móvil.

El ensayo local no sustituye la validación del esquema, permisos, backup y almacenamiento del entorno de destino.

Build final del front: aprobado, con advertencia de presupuesto inicial (527,37 KB frente a 500 KB; límite de error 1 MB). El configurador y la nueva administración se descargan de forma diferida. No se aumentaron presupuestos; la aplicación todavía importa el panel administrativo principal de forma inmediata desde sus rutas. Una optimización global de esas rutas queda fuera de esta entrega.

Verificación posterior de acciones: Chrome probó Inactivar, Activar, Cancelar y Confirmar eliminación tanto para un producto como para un empaque, contra PostgreSQL local aislado. Se verificó que el producto del catálogo y el archivo de imagen siguen accesibles después de retirar su configuración. El formulario móvil no presenta desbordamiento horizontal.

## Galería por producto · 22 de diciembre de 2026

Estado local. No se autoriza el despliegue. Esta sección actualiza el comportamiento de foto única para productos. Los empaques conservan el control anterior.

En Administración → Combinador, editar la opción existente, seleccionar una o varias fotos, revisar la portada y guardar. La primera posición define la portada. Quitar retira la asociación al guardar y conserva el archivo en disco. No enviar una opción publicada sin fotos. En el sitio público se muestran miniaturas a partir de dos fotos. Cambiar la foto actualiza la selección y el resumen de esa sesión sin modificar el catálogo ni duplicar productos.

La API recibe galleryOrder con identificadores existentes de la misma opción y el literal new por cada parte images, en orden. El literal empty borra la selección de un borrador. Sin galleryOrder se conserva la galería en cambios de estado. El campo imageUrl refleja la portada para lectores anteriores. Los cambios concurrentes requieren recargar la revisión.

### Entrega incremental

1. Verificar origen, esquema, historial y permisos reales. Conservar respaldo de PostgreSQL y medios. Revisar el límite multipart del proxy y de la API. Confirmar que no haya despliegue automático. No copiar datos locales.
2. Si el origen tiene los 12 identificadores comprobados, revisar y aplicar primero 20261027-combination-options.sql. Si ya está aplicada, verificar su esquema. Detener ante diferencias. Para la galería usar únicamente deploy/sql/20261222-combination-images.sql, SHA-256 2ae89be11d54c06bd124d7908888161bd0559bbce3f46901b537024623fdafde. Crea core.combination_option_images y copia las referencias de portada para productos sin modificar las columnas existentes. No ejecutar Down.
3. En ventana aprobada suspender ediciones del combinador para evitar cambios entre el copiado de portadas y la activación. Validar FK, índice, una portada coincidente por cada producto con foto y permisos SELECT, INSERT, UPDATE y DELETE del rol de aplicación sobre la tabla nueva. No promover el rol local. Publicar los artefactos aprobados de API y después frontend. Probar permisos, fotos, orden, retiro y resumen en móvil y escritorio antes de liberar ediciones.
4. Ante fallo detener el cambio y conservar tabla, historial y volumen. Para regresar a las versiones anteriores mantener deshabilitada la edición de fotos hasta reconciliar las portadas. No restaurar sobre datos activos.
5. Ensayo reproducible desde la raíz de la API con bash deploy/rehearse-combinations.sh RUTA_ABSOLUTA SHA256. Se verificaron las rutas locales desde 12 y 13 migraciones, incluida repetición del SQL. Las pruebas automatizadas cubren varias fotos con datos de prueba. Falta aceptación manual autenticada. Revisar la advertencia de tamaño del paquete Angular antes de aprobar.
