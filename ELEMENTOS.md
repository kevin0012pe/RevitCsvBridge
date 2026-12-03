# Herramientas de elementos

La ampliación `0.1.0-preview.14` incorpora categorías por regla, revisión filtrada y una ventana de cambio de tipos que permite seguir trabajando en Revit. El estado de compilación, pruebas e instalación se registra en [TESTING.md](TESTING.md). Las DLL se cargan al iniciar Revit; si ya estaba abierto al actualizar, guarde su trabajo y reinícielo.

## Seleccionar elementos

1. En un proyecto, abra **Kebimsky → Elementos → Seleccionar elementos**.
2. Elija **Vista activa**, **Lámina activa**, **Vistas y láminas seleccionadas** o **Todo el proyecto**. En una lámina, **Vista activa** busca en la propia lámina. **Lámina activa** incluye también sus vistas colocadas. En el alcance de varias vistas puede marcar vistas y láminas en la lista. Las vistas de las ventanas gráficas preseleccionadas en Revit aparecen marcadas.
3. Marque las categorías que quiere incluir. **Marcar etiquetas** cubre las categorías de etiquetas del alcance. **Tomar ejemplo** usa un elemento de Revit para buscar por categoría, familia o tipo en el alcance elegido.
4. Pulse **Analizar parámetros** para añadir condiciones de instancia o tipo con **Todas (Y)** o **Cualquiera (O)**. Los parámetros con el sufijo **Elemento etiquetado** corresponden al elemento que identifica la etiqueta. Por ejemplo, use **Departamento** de la habitación para seleccionar sus etiquetas.
5. Use **+ Grupo** para combinar reglas. El selector une los grupos en **Incluir** y resta las coincidencias de **Excluir**. Los grupos **Desactivados** se pueden volver a usar cambiando su estado.
6. **Contar coincidencias** muestra el total de elementos únicos y el recuento por grupo. **Vista previa** muestra el desglose por vista y categoría y permite abrir una vista para revisarla. Vuelva a abrir el selector en el mismo proyecto para recuperar la configuración de la revisión.
7. Elija **Reemplazar**, **Sumar** o **Quitar** y pulse **Seleccionar en Revit**. Revit resalta en azul los elementos visibles. Quitar la última coincidencia de la selección actual deja la selección vacía.

El selector trabaja con el modelo activo y sus elementos de vínculo como instancias. Los elementos internos de un archivo vinculado se pueden seleccionar al abrir ese archivo como modelo activo.

### Importar y exportar configuración del selector

**Exportar configuración** guarda en JSON los grupos con sus estados, alcances, vistas, categorías y filtros, además de la operación sobre la selección actual. Los JSON anteriores se importan con los grupos en **Incluir** y la operación **Reemplazar**.

Los alcances **Vista activa** y **Lámina activa** se aplican al contexto con el que empieza la revisión. En **Vistas y láminas seleccionadas**, Kebimsky busca cada vista por su identificador persistente y luego por su nombre si es inequívoco. Si falta una referencia, puede seleccionar un reemplazo, desactivar el grupo para resolverlo después o cancelar la importación.

## Cambiar familia / tipo

1. Abra un proyecto editable y pulse **Kebimsky → Elementos → Cambiar familia / tipo**.
2. Elija el alcance: **Vista activa**, **Selección actual**, **Lámina activa con sus vistas**, **Vistas y láminas marcadas** o **Proyecto completo**. Se captura al pulsar **Revisar cambios**, de modo que puede cambiar la selección antes de analizar. Solo se modifican elementos del documento anfitrión. Si selecciona una ventana gráfica, **Selección actual** cambia el tipo de la propia ventana gráfica, no lo que hay dentro de su vista. Para cambiar las etiquetas de las vistas colocadas en una lámina, use uno de los dos alcances de láminas (ver [Cambiar dentro de las vistas de una lámina](#cambiar-dentro-de-las-vistas-de-una-lámina)).
3. Elija una **Categoría** para cada cambio. Las listas de origen y destino muestran únicamente familias de esa categoría y los tipos de la familia elegida. Puede combinar reglas de etiquetas de habitación, etiquetas multicategoría y otras categorías mediante **+ Otro cambio**. **Tomar de un elemento** permite completar los datos desde Revit; Esc cancela la selección. El destino debe estar cargado y ser compatible con cada elemento. Un origen vacío acepta cualquier familia o tipo de la categoría elegida; no escriba `*`.
4. Abra **Condiciones opcionales** solo si quiere cambiar algunos elementos del origen. Elija el campo y escriba los textos de inclusión y exclusión. Para un parámetro de instancia o tipo, indique también su nombre. Use `;` o un salto de línea para separar términos.
5. Ordene las reglas con **Subir/Bajar**. Pulse **Revisar cambios** y revise el origen, destino, regla aplicada y motivo de cada resultado. Use **Mostrar solo marcados**, el buscador y el filtro de estado para acotar la tabla. **Marcar visibles** y **Desmarcar visibles** solo afectan a las filas mostradas; los checks ocultos se conservan y se incluyen en el contador total.
6. **Localizar en Revit** selecciona y acerca el elemento de la fila; abre su vista si es una anotación de otra vista. Navegar o localizar no cambia el conjunto analizado. Pulse de nuevo **Revisar cambios** cuando quiera capturar otra vista o selección.
7. Pulse **Aplicar cambios marcados** y confirme el total, incluidos los elementos marcados ocultos por los filtros. La operación se puede deshacer en Revit. Los controles quedan temporalmente deshabilitados mientras Revit procesa una solicitud.

La ventana permanece vinculada al proyecto indicado en su cabecera. Si activa otro proyecto, la herramienta se pausa hasta volver al original; para trabajar en el nuevo, cierre la ventana y vuelva a abrirla allí. Si edita el modelo, los resultados se conservan para consultarlos pero debe actualizar la revisión antes de aplicar. **Actualizar catálogo** vuelve a leer los tipos y estilos disponibles sin cerrar la herramienta. La lectura y escritura del modelo se ejecutan mediante eventos externos de Revit; los lotes grandes pueden ocupar temporalmente la aplicación.

### Cambiar dentro de las vistas de una lámina

- **Lámina activa con sus vistas** revisa la lámina abierta en Revit al pulsar **Revisar cambios** y todas las vistas colocadas en ella.
- **Vistas y láminas marcadas** revisa las vistas y láminas que marque en la lista. Cada lámina marcada incluye sus vistas colocadas. La lista muestra al principio solo láminas; desmarque **Solo láminas** para marcar vistas sueltas. Al abrir la herramienta, y con **Tomar selección de Revit**, se marcan las vistas, láminas y ventanas gráficas seleccionadas en Revit. Si no hay ninguna seleccionada, se conservan las marcas.
- **Tipos de vista que incluir** limita las vistas revisadas: plantas de piso, de techo, estructurales y de área, secciones, alzados, detalles, vistas de diseño, leyendas, vistas 3D, la lámina misma y otras vistas. Por ejemplo, marque una lámina y deje solo **Plantas de piso** para no tocar sus leyendas ni detalles. **La lámina misma** cubre lo dibujado sobre la lámina, incluidas sus ventanas gráficas.
- **Solo anotaciones propias de cada vista** está activa por defecto. Revisa solo los elementos que pertenecen a cada vista: etiquetas, textos, cotas, regiones y demás anotaciones. Si la desactiva, también entran los elementos de modelo visibles en esas vistas, como puertas o muros. Cambiar su tipo afecta a todo el proyecto, no solo a esas vistas. La revisión y la confirmación lo avisan en cada fila.
- La columna **Vista** de la revisión indica a qué vista o lámina pertenece cada elemento. El buscador también filtra por ella.

La configuración de ejemplo [configs/Cambio-CSRT.json](configs/Cambio-CSRT.json) cambia `CSRT_Habitaciongeneral : 2mm` por `CSRT_HabitacionStandar : 2.5mm` en la vista activa. No impone una condición al nombre de habitación: cambia todas las instancias compatibles del origen indicado dentro de ese alcance. Cargue la familia de destino en Revit antes de usarla.

### Anotaciones y láminas

| Categoría en Revit | Qué puede cambiar |
| --- | --- |
| **Cotas** | Tipos compatibles de cotas permanentes. La comprobación incluye sus referencias y textos personalizados. |
| **Cotas de elevación** | Tipos de cotas puntuales, incluidas las NPT. Si cambia la base de elevación, el aviso aparece en la revisión y en la confirmación de las filas marcadas. |
| **Notas de texto** | Estilos de notas existentes. Se comprueban el contenido, el anclaje y los extremos de las directrices. El nuevo estilo puede redistribuir los renglones. |
| **Líneas** | Estilos de líneas de detalle. Elija **Estilos de línea** en el campo Familia o use **Tomar de un elemento**. Se verifica el trazado. |
| **Elementos de detalle** | Tipos de regiones de relleno. Se comprueban sus contornos y se avisa si cambia el enmascaramiento. |
| **Ventanas gráficas** | Tipos que controlan el título y la línea de las vistas en láminas. Se comprueba la vista colocada, la lámina y la posición de la ventana gráfica. |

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

**Exportar configuración** guarda un archivo JSON compartible con alcance, categoría por regla, orden, origen, destino y condiciones. También guarda los tipos de vista, la opción de solo anotaciones y las vistas marcadas (`ViewKinds`, `ViewOwnedOnly` y `Views`, por identificador persistente). Al importar en otro proyecto, las vistas que no existen se quitan de la lista y se avisa cuántas eran. Los JSON anteriores sin estos campos se leen con todos los tipos de vista y con solo anotaciones activa. **Importar configuración** reemplaza la configuración de la ventana y obliga a generar una nueva vista previa. Los tipos se resuelven en cada proyecto por categoría y nombres de familia/tipo; el ID de categoría incorporada evita depender del idioma visible de Revit.

El formato `kebimsky.type-rules` exporta la versión `2` y admite importar la versión `1`. Las reglas antiguas deducen su categoría cuando las familias cargadas permiten identificarla sin ambigüedad; en caso contrario debe elegirla antes de analizar o exportar. Los archivos malformados y versiones desconocidas se rechazan. Si el destino no está cargado, tiene coincidencias ambiguas o no es compatible con un elemento, la vista previa lo indica; la herramienta no carga familias automáticamente. El ejemplo CSRT se mantiene en versión 1 para comprobar esa compatibilidad.

## Limpiar etiquetas

La herramienta revisa las etiquetas Revit del modelo anfitrión con la **vista activa** como alcance. Incluye etiquetas de puertas, barandas, muros, materiales y multicategoría, además de habitaciones, áreas y espacios. Una etiqueta del anfitrión puede apuntar a un elemento local o vinculado. Para retirar una etiqueta que pertenece a un vínculo, abra ese RVT como anfitrión.

1. Active la vista que quiere revisar y pulse **Kebimsky → Elementos → Limpiar etiquetas**.
2. En **Reglas**, seleccione opcionalmente categoría, familia y tipo. Use **Añadir regla** para combinar categorías o criterios. Una etiqueta que cumple los filtros de una regla entra en la revisión si coincide con cualquiera de sus motivos. Basta con que coincida una regla, y cada etiqueta aparece una sola vez.

   - **Solo ? o ???** detecta texto formado únicamente por interrogantes, ignorando espacios y saltos de línea. Es la regla inicial para todas las categorías.
   - **Contiene ?** incluye interrogantes solos y texto mixto como `101 ?`.
   - **Huérfana** detecta etiquetas con referencias perdidas, con o sin interrogantes en el texto. Si la referencia no se puede comprobar, se indica en el motivo.

3. Pulse **Analizar etiquetas** y revise **Resultados**. Puede buscar, filtrar por motivo o pulsar **Localizar en Revit** para revisar una fila en planta. La tabla identifica la categoría, el texto, el origen y el elemento etiquetado cuando se puede resolver. Para habitaciones, muestra su número y nombre.
4. Revise el total marcado y pulse **Eliminar seleccionadas**. La selección automática exige texto compuesto solo por interrogantes y ausencia confirmada del elemento etiquetado. Las demás coincidencias verificables se marcan manualmente. Las etiquetas fijadas, agrupadas o con referencias no comprobables quedan fuera del borrado.

Las vistas dependientes pueden compartir anotaciones con su vista principal. Si Revit indica que el borrado afectaría elementos ajenos a la selección, se revierte el lote y el mensaje identifica la etiqueta y los elementos afectados. Use **Deshacer** en Revit para revertir un lote completado.

### Importar y exportar reglas de limpieza

En **Reglas**, use **Exportar JSON** para compartir la lista y **Importar JSON** para reemplazarla. Tras importar, pulse **Analizar etiquetas** en la vista que quiere revisar. El formato `kebimsky.tag-cleanup-rules`, versión `1`, conserva el orden, los identificadores de categoría y los nombres exactos de familia y tipo. El [ejemplo de limpieza](configs/Limpieza-Etiquetas.json) combina dos reglas. Detecta etiquetas de puertas con interrogantes solos o huérfanas y etiquetas de barandas huérfanas.

## Mover elementos

1. Abra **Kebimsky → Elementos → Mover elementos**. La ventana queda abierta mientras trabaja en Revit.
2. Escriba las dos distancias en metros, como se ve en pantalla. **Horizontal**: positivo mueve a la derecha y negativo a la izquierda. **Vertical**: positivo mueve hacia arriba y negativo hacia abajo. Por ejemplo, `-0.26` y `-0.209` mueven 0,26 m a la izquierda y 0,209 m hacia abajo. Se acepta punto o coma decimal.
3. Seleccione los elementos en Revit y pulse **Mover selección**. El movimiento usa la vista activa: planta, sección, alzado, detalle, vista de diseño, leyenda o lámina. En una planta girada, «abajo» es abajo de la pantalla. En una sección, «abajo» es hacia cotas menores.
4. Cada pulsación mueve de nuevo la selección. **Ctrl+Z** en Revit deshace un movimiento completo.
5. Para guardar un desplazamiento, escriba un nombre y pulse **Guardar**. Al elegirlo en la lista se cargan sus valores. **Eliminar** quita el guardado elegido.
6. **Exportar…** guarda en un JSON los valores actuales y la lista. **Importar…** añade los desplazamientos de un JSON (los de igual nombre se reemplazan) y carga sus valores.

Al abrir la herramienta aparecen los últimos valores usados, cargados o escritos. La configuración se guarda en `%LOCALAPPDATA%\Kebimsky\Mover\desplazamientos.json`.

No se mueven, y se informa cuántos son, los elementos bloqueados con chincheta y los miembros de un grupo cuyo grupo no está seleccionado. Si Revit muestra un error y se cancela, no se mueve ningún elemento. La ventana trabaja con el proyecto en el que se abrió: para usarla en otro proyecto, ciérrela y ábrala de nuevo.

## Comportamiento y límites

- Cambiar reglas, alcance u opciones, o editar el documento, invalida la vista previa. Se vuelve a comprobar el modelo al aplicar. En la limpieza, cambiar de vista exige analizar de nuevo. Los filtros de la tabla y la selección de filas se pueden ajustar sobre los resultados actuales.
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
