# Cambiar familias y tipos; limpiar etiquetas de habitaciones

Estas herramientas añaden **dos botones** al panel **Elementos** de la pestaña **Kebimsky**. La herramienta existente **Parámetros CSV** permanece disponible en su panel.

La versión `0.1.0-preview.13` está compilada e instalada para el usuario actual en **Revit 2023 y 2025**. Abra Revit para cargarla; si había una sesión abierta, guarde su trabajo y reiníciela. Los manifiestos están en `%APPDATA%\Autodesk\Revit\Addins\2023\Kebimsky.addin` y `%APPDATA%\Autodesk\Revit\Addins\2025\Kebimsky.addin`. Se respaldaron los registros anteriores. La instalación está verificada; la ejecución de las herramientas dentro de Revit sigue pendiente.

## Cambiar familia / tipo

1. Abra un proyecto editable y pulse **Kebimsky → Elementos → Cambiar familia / tipo**.
2. Elija el alcance: **Vista activa**, **Selección** o **Proyecto**. La selección corresponde a los elementos seleccionados en Revit antes de abrir la herramienta. Solo se modifican elementos del documento anfitrión.
3. En **Qué quieres cambiar**, elija la familia y el tipo actuales. En **Por cuál reemplazarlo**, elija la nueva familia y el nuevo tipo. El destino debe estar cargado en el proyecto y ser compatible con el elemento. Un origen vacío acepta cualquier familia o tipo en ese campo; no escriba `*` para indicar cualquiera.
4. Abra **Condiciones opcionales** solo si quiere cambiar algunos elementos del origen. Elija el campo y escriba los textos de inclusión y exclusión. Para un parámetro de instancia o tipo, indique también su nombre. Use `;` o un salto de línea para separar términos.
5. Ordene las reglas con **Subir/Bajar**. Pulse **Revisar cambios** y revise el origen, destino, regla aplicada y motivo de cada resultado.
6. Marque únicamente las filas que desea cambiar y pulse **Aplicar cambios marcados**. Confirme el conjunto revisado. La operación se puede deshacer en Revit.

La configuración de ejemplo [configs/Cambio-CSRT.json](configs/Cambio-CSRT.json) cambia `CSRT_Habitaciongeneral : 2mm` por `CSRT_HabitacionStandar : 2.5mm` en la vista activa. No impone una condición al nombre de habitación: cambia todas las instancias compatibles del origen indicado dentro de ese alcance. Cargue la familia de destino en Revit antes de usarla.

### Cómo se evalúan las condiciones

- Los campos disponibles son **Nombre de habitación**, **Número de habitación**, **Departamento de habitación**, **Nombre de elemento**, **Parámetro de instancia** y **Parámetro de tipo**. Los tres primeros se obtienen de la habitación asociada cuando el elemento es una etiqueta de habitación; pueden leerse de habitaciones vinculadas disponibles sin modificar el vínculo.
- Cada término busca una parte del texto. La comparación ignora mayúsculas y espacios repetidos y normaliza Unicode. Las tildes se conservan: `habitación` y `habitacion` son distintos.
- **Cualquiera (O)** exige al menos una inclusión. **Todas (Y)** exige todas las inclusiones.
- Cualquier coincidencia en **Excluir** descarta esa regla, también cuando se utiliza **Cualquiera**.
- Sin inclusiones, la regla acepta cualquier valor existente que no coincida con las exclusiones. Sin inclusiones ni exclusiones, la regla es incondicional y no necesita leer el campo.
- Si el campo o parámetro no existe, no satisface una condición. Un parámetro ausente no se trata como texto vacío.
- Se usa la **primera regla habilitada que coincida**. Si ninguna coincide, el elemento conserva su tipo. Una exclusión descarta esa regla; otra regla posterior aún puede coincidir.
- Para un destino de respaldo, añada al final una regla sin condiciones, con el mismo filtro de origen. El respaldo debe ser una decisión explícita.

Ejemplo: con **Incluir** `baño;accesible`, **Cualquiera** acepta un nombre que contenga una u otra palabra; **Todas** exige ambas. Con **Incluir** `baño` y **Excluir** `accesible`, esa regla no acepta `BAÑO ACCESIBLE`.

### Importar y exportar configuración

**Exportar configuración** guarda un archivo JSON compartible con alcance, orden de reglas, origen, destino y condiciones. **Importar configuración** reemplaza la configuración de la ventana y obliga a generar una nueva vista previa. El archivo no contiene IDs de elementos como identidad de los tipos: en cada proyecto se resuelven los nombres de familia y tipo.

El formato `kebimsky.type-rules` usa la versión `1`. Los archivos malformados, versiones desconocidas y configuraciones no válidas se rechazan. Si el destino no está cargado, tiene coincidencias ambiguas o no es compatible con un elemento, la vista previa lo indica; la herramienta no carga familias automáticamente.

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

- Cambiar reglas, alcance u opciones invalida la vista previa. Se vuelve a comprobar el modelo al aplicar.
- Se conservan los elementos fuera del alcance seleccionado. No se modifican documentos vinculados ni se guarda o sincroniza automáticamente el RVT.
- Se usa el cambio de tipo nativo de Revit. No se crean parámetros ni se remapean parámetros incompatibles entre familias; revise el resultado cuando las familias tengan esquemas diferentes.
- Las operaciones se agrupan para deshacerlas como una sola acción. Si Revit rechaza una modificación o el borrado incluye dependientes ajenos a la selección revisada, se revierte la operación.
- La compatibilidad de un tipo depende de Revit y de las restricciones del modelo, incluidos grupos, hospedaje y propiedad en modelos colaborativos.
- La compilación y las pruebas automatizadas no sustituyen una validación funcional en Revit. **La ejecución de estas dos herramientas dentro de Revit queda pendiente hasta que se documente una prueba con un modelo.**

## Validación automatizada de esta ampliación

El 14 de noviembre de 2026 pasaron **60 pruebas del núcleo** tanto en `net48` como en `net8.0`, incluidas diez pruebas nuevas de reglas, interrogantes y configuración JSON. La comprobación de interfaz pasó **21 verificaciones** con las ventanas WPF reales y un servicio simulado: carga inicial, vista previa, selección, lectura de valores editados e invalidación de resultados al cambiar condiciones, alcance o destino. Las capturas normales y de tamaño mínimo se revisaron en `artifacts/element-tools-ui`.

La comprobación de interfaz no carga Revit ni escribe en modelos. Para repetirla desde la raíz de Kebimsky:

```powershell
dotnet run --project tools/ElementToolsUiSmoke/ElementToolsUiSmoke.csproj -c Release -- artifacts/element-tools-ui
```
