# Cambiar familias y tipos; limpiar etiquetas de habitaciones

Estas herramientas añaden **dos botones** al panel **Elementos** de la pestaña **Kebimsky**. La herramienta existente **Parámetros CSV** permanece disponible en su panel.

La ampliación `0.1.0-preview.14` incorpora categorías por regla, revisión filtrada y una ventana de cambio de tipos que permite seguir trabajando en Revit. El estado de compilación, pruebas e instalación se registra en [TESTING.md](TESTING.md). Las DLL se cargan al iniciar Revit; si ya estaba abierto al actualizar, guarde su trabajo y reinícielo.

## Cambiar familia / tipo

1. Abra un proyecto editable y pulse **Kebimsky → Elementos → Cambiar familia / tipo**.
2. Elija el alcance: **Vista activa**, **Selección actual** o **Proyecto completo**. Se captura al pulsar **Revisar cambios**, de modo que puede cambiar la selección antes de analizar. Solo se modifican elementos del documento anfitrión.
3. Elija una **Categoría** para cada cambio. Las listas de origen y destino muestran únicamente familias de esa categoría y los tipos de la familia elegida. Puede combinar reglas de etiquetas de habitación, etiquetas multicategoría y otras categorías mediante **+ Otro cambio**. **Tomar de un elemento** permite completar los datos desde Revit; Esc cancela la selección. El destino debe estar cargado y ser compatible con cada elemento. Un origen vacío acepta cualquier familia o tipo de la categoría elegida; no escriba `*`.
4. Abra **Condiciones opcionales** solo si quiere cambiar algunos elementos del origen. Elija el campo y escriba los textos de inclusión y exclusión. Para un parámetro de instancia o tipo, indique también su nombre. Use `;` o un salto de línea para separar términos.
5. Ordene las reglas con **Subir/Bajar**. Pulse **Revisar cambios** y revise el origen, destino, regla aplicada y motivo de cada resultado. Use **Mostrar solo marcados**, el buscador y el filtro de estado para acotar la tabla. **Marcar visibles** y **Desmarcar visibles** solo afectan a las filas mostradas; los checks ocultos se conservan y se incluyen en el contador total.
6. **Localizar en Revit** selecciona y acerca el elemento de la fila; abre su vista si es una anotación de otra vista. Navegar o localizar no cambia el conjunto analizado. Pulse de nuevo **Revisar cambios** cuando quiera capturar otra vista o selección.
7. Pulse **Aplicar cambios marcados** y confirme el total, incluidos los elementos marcados ocultos por los filtros. La operación se puede deshacer en Revit. Los controles quedan temporalmente deshabilitados mientras Revit procesa una solicitud.

La ventana permanece vinculada al proyecto indicado en su cabecera. Si activa otro proyecto, la herramienta se pausa hasta volver al original; para trabajar en el nuevo, cierre la ventana y vuelva a abrirla allí. Si edita el modelo, los resultados se conservan para consultarlos pero debe actualizar la revisión antes de aplicar. **Actualizar familias** vuelve a leer los tipos cargados sin cerrar la herramienta. La lectura y escritura del modelo se ejecutan mediante eventos externos de Revit; los lotes grandes pueden ocupar temporalmente la aplicación.

La configuración de ejemplo [configs/Cambio-CSRT.json](configs/Cambio-CSRT.json) cambia `CSRT_Habitaciongeneral : 2mm` por `CSRT_HabitacionStandar : 2.5mm` en la vista activa. No impone una condición al nombre de habitación: cambia todas las instancias compatibles del origen indicado dentro de ese alcance. Cargue la familia de destino en Revit antes de usarla.

### Cómo se evalúan las condiciones

- Los campos disponibles dependen de la categoría. **Nombre de habitación**, **Número de habitación** y **Departamento de habitación** corresponden a habitaciones/Room Tags; pueden leerse de habitaciones vinculadas disponibles sin modificar el vínculo. **Nombre de elemento**, **Parámetro de instancia** y **Parámetro de tipo** corresponden al propio elemento o su tipo. En etiquetas multicategoría, estos parámetros no se leen automáticamente del elemento etiquetado.
- Cada término busca una parte del texto. La comparación ignora mayúsculas y espacios repetidos y normaliza Unicode. Las tildes se conservan: `habitación` y `habitacion` son distintos.
- **Cualquiera (O)** exige al menos una inclusión. **Todas (Y)** exige todas las inclusiones.
- Cualquier coincidencia en **Excluir** descarta esa regla, también cuando se utiliza **Cualquiera**.
- Sin inclusiones, la regla acepta cualquier valor existente que no coincida con las exclusiones. Sin inclusiones ni exclusiones, la regla es incondicional y no necesita leer el campo.
- Si el campo o parámetro no existe, no satisface una condición. Un parámetro ausente no se trata como texto vacío.
- Se usa la **primera regla habilitada que coincida**. Si ninguna coincide, el elemento conserva su tipo. Una exclusión descarta esa regla; otra regla posterior aún puede coincidir.
- Para un destino de respaldo, añada al final una regla sin condiciones, con el mismo filtro de origen. El respaldo debe ser una decisión explícita.

Ejemplo: con **Incluir** `baño;accesible`, **Cualquiera** acepta un nombre que contenga una u otra palabra; **Todas** exige ambas. Con **Incluir** `baño` y **Excluir** `accesible`, esa regla no acepta `BAÑO ACCESIBLE`.

### Importar y exportar configuración

**Exportar configuración** guarda un archivo JSON compartible con alcance, categoría por regla, orden, origen, destino y condiciones. **Importar configuración** reemplaza la configuración de la ventana y obliga a generar una nueva vista previa. Los tipos se resuelven en cada proyecto por categoría y nombres de familia/tipo; el ID de categoría incorporada evita depender del idioma visible de Revit.

El formato `kebimsky.type-rules` exporta la versión `2` y admite importar la versión `1`. Las reglas antiguas deducen su categoría cuando las familias cargadas permiten identificarla sin ambigüedad; en caso contrario debe elegirla antes de analizar o exportar. Los archivos malformados y versiones desconocidas se rechazan. Si el destino no está cargado, tiene coincidencias ambiguas o no es compatible con un elemento, la vista previa lo indica; la herramienta no carga familias automáticamente. El ejemplo CSRT se mantiene en versión 1 para comprobar esa compatibilidad.

## Limpiar etiquetas ?

1. Active la vista que quiere revisar y pulse **Kebimsky → Elementos → Limpiar etiquetas ?**.
2. Elija los criterios de detección:
   - **Solo interrogantes:** texto compuesto únicamente por `?`, ignorando espacios y saltos de línea.
   - **Contiene interrogantes:** también detecta texto mixto, por ejemplo `101 ?`. Actívelo solo si ese texto representa un error en su modelo.
   - **Huérfanas:** etiquetas sin una referencia de habitación válida.
   - **Sin habitación:** etiquetas cuya habitación no se puede resolver, siempre que el vínculo necesario esté disponible.
3. Genere la vista previa. Revise el texto y el motivo; desmarque las etiquetas que quiera conservar.
4. Pulse **Eliminar seleccionadas** y confirme la cantidad revisada.

La limpieza está limitada a **etiquetas de habitaciones de la vista activa**. Las etiquetas fijadas, las que pertenecen a grupos y las asociadas a vínculos descargados o no comprobables se omiten. Estar fuera del contorno de la habitación (`IsInRoom == false`) no es por sí solo motivo de borrado. El borrado no se ejecuta al abrir la ventana ni al generar la vista previa.

## Comportamiento y límites

- Cambiar reglas, alcance u opciones invalida la vista previa. Editar el documento también invalida la revisión del cambio de tipos. Se vuelve a comprobar el modelo al aplicar. Los filtros de lectura, checks y la navegación no cambian el conjunto revisado.
- Se conservan los elementos fuera del alcance seleccionado. No se modifican documentos vinculados ni se guarda o sincroniza automáticamente el RVT.
- Se usa el cambio de tipo nativo de Revit. Se comprueban posición, fijación y, en Room Tags e IndependentTags, referencias y líneas directrices antes/después; si no se conservan, se revierte el lote. No se crean parámetros ni se remapean parámetros incompatibles entre familias; revise el resultado cuando las familias tengan esquemas diferentes.
- Las operaciones se agrupan para deshacerlas como una sola acción. Si Revit rechaza una modificación o el borrado incluye dependientes ajenos a la selección revisada, se revierte la operación.
- La compatibilidad de un tipo depende de Revit y de las restricciones del modelo, incluidos grupos, hospedaje y propiedad en modelos colaborativos.
- La compilación y las pruebas automatizadas no sustituyen una validación funcional en Revit. **La ejecución de estas dos herramientas dentro de Revit queda pendiente hasta que se documente una prueba con un modelo.**

## Validación automatizada de esta ampliación

El 14 de noviembre de 2026 pasaron **60 pruebas del núcleo** tanto en `net48` como en `net8.0`, incluidas diez pruebas nuevas de reglas, interrogantes y configuración JSON. La comprobación de interfaz pasó **21 verificaciones** con las ventanas WPF reales y un servicio simulado: carga inicial, vista previa, selección, lectura de valores editados e invalidación de resultados al cambiar condiciones, alcance o destino. Las capturas normales y de tamaño mínimo se revisaron en `artifacts/element-tools-ui`.

La comprobación de interfaz no carga Revit ni escribe en modelos. Para repetirla desde la raíz de Kebimsky:

```powershell
dotnet run --project tools/ElementToolsUiSmoke/ElementToolsUiSmoke.csproj -c Release -- artifacts/element-tools-ui
```
