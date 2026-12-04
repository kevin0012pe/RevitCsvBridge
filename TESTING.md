# Comprobaciones de Kebimsky y entregas anteriores

## Iconos «plano técnico» y botones beta atenuados — 0.1.0-preview.32 — 04/12/2026

- **Cambio:** `RibbonIcons` dibuja los seis iconos como línea azul marino con acento ámbar sobre fondo transparente. Parámetros CSV, Mover elementos y Cambiar membrete, en fase beta, se dibujan atenuados hacia gris. Cada icono tiene variante para cinta clara y oscura. En Revit 2025 se elige con `UIThemeManager.CurrentTheme` y se vuelve a aplicar en `ThemeChanged`; en Revit 2023 se usa siempre la clara.
- **Comprobado:** `BuildPackage.ps1` terminó sin errores para Revit 2023 y 2025, con sus pruebas del núcleo, de interfaz y la verificación de cada MSI. Se generó además el MSI combinado `Kebimsky-0.1.0-preview.32-Revit2023-2025-SingleUser.msi` (66 archivos, verificado sin instalar). Los iconos se renderizaron fuera de Revit con el mismo código y se revisaron en claro y oscuro, a 32 y 16 px.
- **Instalado:** con `Install.ps1` para el usuario actual en 2023 y 2025. Un registro `Kebimsky.addin` por año apunta a `0.1.0-preview.32` y la huella de `Kebimsky.dll` coincide con el paquete. Revit 2023 estaba abierto: carga la versión nueva al reiniciarlo.
- **Pendiente en Revit:** ver los iconos en la cinta real (contraste, tamaño pequeño) y el cambio de tema claro/oscuro en Revit 2025.

## Mover elementos — 0.1.0-preview.31 — 03/12/2026

- Botón nuevo **Elementos → Mover elementos**: ventana no modal con dos distancias en metros como se ve en pantalla (horizontal: + derecha / − izquierda; vertical: + arriba / − abajo), **Mover selección**, lista de desplazamientos guardados con nombre y **Importar…/Exportar…** en JSON `kebimsky.move-offsets` v1. Valores iniciales `-0.26; -0.209`. La configuración se guarda en `%LOCALAPPDATA%\Kebimsky\Mover\desplazamientos.json`; el último desplazamiento usado, cargado o escrito es el valor por defecto al abrir.
- En Revit usa `RightDirection` y `UpDirection` de la vista activa y `ElementTransformUtils.MoveElements` en una sola transacción. Admite plantas, secciones, alzados, detalles, vistas de diseño, leyendas y láminas. Omite e informa los elementos con chincheta y los miembros de grupo cuyo grupo no está seleccionado.
- Ejecutado: 74/74 pruebas del núcleo en .NET Framework 4.8 y .NET 8 (3 nuevas: lectura de distancias, ida y vuelta/combinación y rechazo de archivos no válidos). ElementToolsUiSmoke con 23 comprobaciones nuevas y capturas `mover-inicial.png` y `mover-guardados.png`.
- Entrega `0.1.0-preview.31` (MSI `0.1.31`) generada con `BuildPackage.ps1` para Revit 2023 y 2025 (pruebas del núcleo, UiSmoke, ElementToolsUiSmoke, carga WPF de 2025 y verificación de ambos MSI) e instalada el 03/12/2026 con `Install.ps1` en `Kebimsky/0.1.0-preview.31`. Hashes verificados y un único registro por año; Revit estaba cerrado. Generada desde el árbol de trabajo sin confirmar sobre `8ef58a3`; incluye los iconos nuevos de la cinta (`RibbonIcons.cs`), que estaban en curso en otra sesión.
- Iconos de la cinta rehechos en `RibbonIcons.cs` como dibujos vectoriales con un tema común: losa redondeada con degradado por panel (verde Datos, azul Elementos, rojo anaranjado Limpiar, morado Planos), objeto en blanco e insignia de acción abajo a la derecha. **Parámetros CSV** pasa a ser una hoja con «CSV» y flechas de importar/exportar. `RibbonIcon16/32.png` se regeneraron con ese dibujo y solo los usa la prueba de carga WPF. Revisados en una vista previa a 16, 32 y 64 px sobre fondo claro y oscuro; pendiente verlos en la cinta de Revit 2023 y 2025.
- No ejecutado en Revit: el movimiento real (`ElementToolsService.MoveSelection`). Pendiente: mover en una planta, en una planta girada, en una sección y en un alzado y medir el resultado; elemento con chincheta; miembro de grupo; elemento hospedado (puerta); deshacer con Ctrl+Z; cerrar y reabrir Revit y comprobar los valores por defecto.

## Cambiar familia / tipo dentro de las vistas de una lámina — 0.1.0-preview.30 — 03/12/2026

- Dos alcances nuevos: **Lámina activa con sus vistas** y **Vistas y láminas marcadas**. Cada lámina incluye sus vistas colocadas. Se añaden un filtro **Tipos de vista que incluir**, la opción **Solo anotaciones propias de cada vista** (activa por defecto; usa `ElementOwnerViewFilter`) y la columna **Vista** en la revisión. Fuera de esa opción, los elementos de modelo se marcan con un aviso: su cambio de tipo afecta a todo el proyecto. **Selección actual** no cambia: una ventana gráfica seleccionada sigue cambiando su propio tipo.
- La resolución lámina → vistas colocadas, la validez de las vistas y la preselección desde Revit pasan a `SheetViewScope`, compartido con el Selector de elementos, que no cambia su comportamiento.
- JSON `kebimsky.type-rules` v2: campos opcionales `ViewKinds`, `ViewOwnedOnly` y `Views`. Los alcances nuevos se añaden al final del enum, así que los números guardados de los alcances anteriores no cambian. Los archivos anteriores siguen cargando.
- Ejecutado: 71/71 pruebas del núcleo en .NET Framework 4.8 y .NET 8, con comprobaciones nuevas de ida y vuelta, compatibilidad y rechazo de tipos de vista o vistas no válidos. ElementToolsUiSmoke con 13 comprobaciones nuevas (panel, filtro, preselección, buscador, aviso de modelo, JSON, columna Vista) y capturas `cambiar-lamina-activa.png` y `cambiar-vistas-marcadas(-minimo).png`. Compilación `Release.R23` y `Release.R25` sin errores; siguen las dos advertencias CS0649. Carga WPF de 2025 correcta.
- Entrega `0.1.0-preview.30` (MSI `0.1.30`) generada con `BuildPackage.ps1` para Revit 2023 y 2025 (pruebas del núcleo, UiSmoke, ElementToolsUiSmoke, carga WPF de 2025 y verificación de ambos MSI) e instalada el 03/12/2026 con `Install.ps1` en `Kebimsky/0.1.0-preview.30`. Hashes verificados y un único registro por año. Generada desde el árbol de trabajo sin confirmar sobre `8ef58a3`. Revit 2023 estaba abierto durante la instalación: carga la versión nueva al reiniciarlo.
- No ejecutado en Revit. Pendiente: en una lámina con plantas, una leyenda y un detalle, cambiar etiquetas con **Lámina activa** y solo **Plantas de piso**, y comprobar que la leyenda no cambia. Marcar dos láminas y una vista suelta. Seleccionar ventanas gráficas antes de abrir la herramienta: deben aparecer marcadas sus vistas. Desactivar **Solo anotaciones** y comprobar el aviso en las puertas. Comprobar que **Localizar** abre la vista correcta y que el Selector de elementos sigue igual con **Lámina activa**.

## Progreso, Cancelar y catálogo de vínculos en la exportación CSRT/COBie — 0.1.0-preview.29 — 02/12/2026

- La exportación larga se ejecuta por tramos de unos 150 ms (un `ExternalEvent` por tramo) con barra de progreso y botón «Cancelar». El resumen JSON añade `VinculosDeParametros` y `ParametrosSinVinculoDeProyecto`. El formato del CSV no cambia.
- Ejecutado: 71/71 pruebas del núcleo en .NET Framework 4.8 y .NET 8 (una nueva: avance por tramos en las tres etapas, progreso que no retrocede, cancelación sin tocar el archivo anterior ni dejar temporales, mismo contenido byte a byte que la escritura de una vez, catálogo de vínculos en el JSON). UiSmoke: progreso a 100 %, «Cancelar» habilitado con el resto de órdenes en espera, cancelación que conserva la exportación anterior (captura `exportar-largo-progreso.png`).
- Entrega `0.1.0-preview.29` (MSI `0.1.29`) generada con `BuildPackage.ps1` para Revit 2023 y 2025 (pruebas del núcleo, UiSmoke, ElementToolsUiSmoke, carga WPF de 2025 y verificación de ambos MSI) e instalada el 02/12/2026 en `Kebimsky/0.1.0-preview.29`; hashes verificados y un único registro por año. Siguen las dos advertencias CS0649 de preview.28. Generada desde el árbol de trabajo sin confirmar sobre `7ea6f1a`.
- No ejecutado en Revit: `RevitLongExportService` y `RevitLongExportSession` siguen solo compilados contra las API de 2023 y 2025. Pendiente: que la ventana se repinte y acepte «Cancelar» entre tramos, la detención al editar el modelo durante la lectura (`DocumentChanged`), la lectura de `ParameterBindings` y todo lo pendiente de preview.28.

## Exportación CSRT/COBie en formato largo — 0.1.0-preview.28 — 02/12/2026

- Nueva exportación de solo lectura (botón «Exportar CSRT/COBie…», opción «Solo la selección») según `ESPEC_Llenado_NoAplica_CSV.md`, sección 5. No aplica reglas de llenado ni escribe en el modelo.
- Ejecutado: 70/70 pruebas del núcleo (dos nuevas: vacío frente a 0, texto con `;`, comillas, salto de línea y Unicode, espacios, resumen JSON, dos exportaciones con la misma huella, rechazo de filas desordenadas, repetidas o incoherentes conservando el archivo anterior). UiSmoke con el flujo estimar → confirmar → escribir sobre un modelo simulado.
- Entrega `0.1.0-preview.28` (MSI `0.1.28`) generada con `BuildPackage.ps1` para Revit 2023 y 2025 e instalada el 02/12/2026 en `Kebimsky/0.1.0-preview.28`; hashes verificados y un único registro por año. La compilación deja dos advertencias CS0649 por los campos `ConfirmOverride` y `LongExportPathOverride`, que solo asignan las pruebas. Generada desde el árbol de trabajo sin confirmar sobre `7ea6f1a`.
- No ejecutado: la lectura real de Revit (`RevitLongExportService`) solo está compilada contra las API de 2023 y 2025. Fases, grupos, worksets, propietario, `VariaEnGrupos`, unidades y rendimiento en un modelo grande están pendientes de prueba en Revit.
- Pendiente en Revit: exportar una selección pequeña y contrastar 5–10 filas con las propiedades del elemento; exportar dos veces sin cambios y comparar `Sha256Csv`; exportar todo el modelo y revisar tiempo, tamaño y advertencias del resumen.

## Parámetros CSV: selección múltiple de columnas y eliminar presets — 0.1.0-preview.27 — 02/12/2026

- Columnas del CSV: selección con Mayús/Ctrl; Subir, Bajar y Quitar actúan sobre todas las seleccionadas y conservan la selección.
- Presets: botón «Eliminar» con confirmación; solo borra archivos de la carpeta de presets y no cambia la configuración abierta.
- Ejecutado: UiSmoke con comprobaciones nuevas de ambos puntos y de que la fila de presets sigue en una línea.
- Entrega `0.1.0-preview.27` (MSI `0.1.27`) generada con `BuildPackage.ps1` para Revit 2023 y 2025 e instalada el 02/12/2026 en `Kebimsky/0.1.0-preview.27`. Generada desde el árbol de trabajo sin confirmar sobre `7ea6f1a`.
- Pendiente en Revit: seleccionar varias columnas con el ratón y moverlas; eliminar un preset real.

## Parámetros CSV: cobertura, candado y categorías planificables — 0.1.0-preview.26 — 02/12/2026

- Categorías: «Solo planificables» (`ViewSchedule.IsValidCategoryForSchedule`, más planos y vistas), activo al inicio.
- Parámetros: cobertura por categoría («2/3 categorías» y detalle por elementos en el tooltip), candado de solo lectura total o parcial con su motivo, «Ver solo marcados», «Solo comunes a todas», «Ocultar solo lectura», «Marcar visibles», «Ninguno», contador y marca «ya es columna». Aviso al superar 256 columnas.
- Vista previa: «— no aplica —» en las celdas de elementos sin el parámetro, tomado del manifiesto; el CSV y el JSON no cambian.
- Ejecutado: UiSmoke con comprobaciones nuevas para todo lo anterior (capturas `exportar-cobertura.png` y `vista-previa-no-aplica.png`).
- Entrega `0.1.0-preview.26` (MSI `0.1.26`) generada con `BuildPackage.ps1` para Revit 2023 y 2025 (68/68 pruebas del núcleo, UiSmoke y carga WPF de 2025) e instalada el 02/12/2026 en `Kebimsky/0.1.0-preview.26`; hashes verificados y un único registro por año. Generada desde el árbol de trabajo sin confirmar sobre `7ea6f1a`.
- Pendiente en Revit: comprobar que «Solo planificables» quita cámaras, camino de sol y puntos base y conserva muros, suelos, planos y vistas; revisar candados (Área, Altura desconectada) y la cobertura en un modelo real.

## Parámetros CSV: diseño ajustable — 0.1.0-preview.25 — 01/12/2026

- Presets en una sola fila; cuatro divisores arrastrables (columna izquierda, origen/categorías, parámetros/columnas y parámetros/filtros); tamaño de 90 % a 160 % para la ventana y la vista previa, también con Ctrl + rueda; tamaño de ventana, divisores y tamaño del texto guardados por usuario.
- Las categorías con el mismo nombre en Revit se distinguen (las dos «Vistas»: `OST_Views` y `OST_Viewers`), y «Ver solo marcadas» oculta al momento la categoría que se desmarca.
- Ejecutado: compilación `Release.R23` y `Release.R25` sin errores ni advertencias; UiSmoke correcto para 2023 y 2025, con comprobaciones de la fila de presets, los cuatro divisores, el tamaño del texto, los nombres de categoría y el filtro de marcadas. UiSmoke usa un archivo de diseño temporal y no toca el del usuario.
- Entrega `0.1.0-preview.25` (MSI `0.1.25`) generada con `BuildPackage.ps1` para Revit 2023 y 2025, con todas sus comprobaciones (incluida la carga WPF de 2025) y ambos MSI verificados. Instalada el 01/12/2026 para el usuario actual en `Kebimsky/0.1.0-preview.25`; hashes verificados y un único registro por año. Generada desde el árbol de trabajo sin confirmar sobre `7ea6f1a`.
- Pendiente en Revit: arrastrar los divisores, cerrar y volver a abrir la ventana (debe recordar medidas y tamaño), y comprobar las dos «Vistas» en un modelo real.

## Parámetros CSV: ventana no modal y mejoras de Exportar — 01/12/2026 (sin entrega)

- **Ventana no modal:** Parámetros CSV ya no bloquea Revit. Las lecturas y escrituras pasan por un ExternalEvent (`RevitGatewayDispatcher`); el resultado vuelve al hilo de la ventana mediante su Dispatcher. Mientras Revit procesa, la ventana desactiva sus controles. Una sola ventana por sesión, cerrada al cerrar su proyecto o Revit.
- **Exportar:** casilla **Mostrar vínculos**; buscador de categorías, **Solo de modelo** y **Ver solo marcadas**; etiquetas que distinguen parámetros con el mismo nombre; parámetros de ID ocultos por defecto; volver a analizar conserva columnas y filtros; vista previa en ventana propia (hasta 1000 filas, búsqueda, orden, columnas técnicas al final y ocultas por defecto, encabezados `__UniqueId` sin perder guiones bajos).
- Ejecutado: 68/68 pruebas del núcleo en .NET Framework 4.8, .NET 8 y .NET 10. Compilación `Release.R23` y `Release.R25` sin errores ni advertencias. UiSmoke correcto para 2023 y 2025, con pruebas nuevas de vínculos, categorías, etiquetas, conservación al reanalizar, ventana de vista previa y solicitudes que Revit procesa más tarde. ElementToolsUiSmoke correcto. R27 no se compiló.
- Entrega `0.1.0-preview.24` (MSI `0.1.24`) generada con `BuildPackage.ps1` para Revit 2023 y 2025: pruebas del núcleo, UiSmoke, ElementToolsUiSmoke y, para 2025, la carga WPF con dos instancias de la DLL (incluida la nueva ventana de vista previa). Ambos MSI pasaron su verificación. Instalada el 01/12/2026 para el usuario actual con `Install.ps1` en `Kebimsky/0.1.0-preview.24`; hashes SHA-256 verificados y un único manifiesto con el AddInId por año. Se generó desde el árbol de trabajo sin confirmar sobre `bebdd50`. El paquete de 2023 se compiló antes de añadir una comprobación de nulos que solo usa la prueba de carga WPF de 2025.
- **Pendiente en Revit:** abrir la ventana y seguir trabajando en Revit (seleccionar, cambiar de vista); analizar, exportar, importar y aplicar con la ventana abierta; comprobar que deshacer revierte la importación; cambiar de proyecto activo con la ventana abierta (debe avisar que el modelo activo cambió); cerrar el proyecto (la ventana debe cerrarse); ejecutar una operación mientras otro comando de Revit está activo.

## Números legibles y aceptación de avisos — 30/11/2026 (sobre preview.23, sin entrega)

- Los valores numéricos del CSV usan el texto exacto más corto y, cuando proceden de Revit, se redondean a 12 cifras significativas para ocultar el ruido de conversión. `RawValue` sigue guardando el valor interno exacto con 17 cifras, de modo que la detección de cambios no varía.
- Nueva opción **Aceptar avisos de Revit** al importar, desactivada por defecto. Las advertencias se aceptan con `DeleteWarning` y se listan en el informe con sus ID; los errores siempre revierten.
- Ejecutado sobre preview.23: 68/68 pruebas del núcleo en .NET Framework 4.8, .NET 8 y .NET 10, incluidas 20 000 comprobaciones de ida y vuelta exacta y la compatibilidad con exportaciones de 17 cifras. Compilación `Release.R23` y `Release.R25` sin errores ni advertencias. UiSmoke correcto para 2023 y 2025, incluidos el enlace y el valor inicial de la nueva casilla, y que la casilla no invalida la vista previa. R27 no se compiló porque este equipo no tiene las referencias de Revit 2027. No se generó DLL de entrega, paquete ni MSI.
- Pendiente en Revit: exportar longitudes y áreas y confirmar que el CSV muestra valores limpios; reimportar sin editar debe dar cero cambios. Repetir un valor de Marca en dos elementos: sin la opción debe revertirse; con la opción debe aplicarse y el informe debe listar el aviso.

## Selector ampliado — 0.1.0-preview.23

- Pasaron las 66 pruebas del núcleo en .NET Framework 4.8 y .NET 8 y las comprobaciones WPF para Revit 2023 y 2025. Las pruebas cubren grupos de inclusión, exclusión y desactivación, vista previa con recuento de elementos únicos, selección a partir de un ejemplo, operaciones sobre la selección y reasignación al importar JSON.
- Se verificaron las dependencias de ambos paquetes y los 66 archivos embebidos del MSI combinado. Queda pendiente la prueba de estas ampliaciones sobre un modelo abierto en Revit.

## Configuración JSON del selector — 0.1.0-preview.22

- Pasaron las 66 pruebas del núcleo en .NET Framework 4.8 y .NET 8. Las nuevas pruebas cubren el orden de los grupos, los filtros anidados, los identificadores de categoría de 64 bits, los archivos inválidos y la conservación de un archivo existente si falla la exportación.

## Selector de elementos — 0.1.0-preview.21

- En Revit 2023.1 se probó el adaptador del selector sobre una copia del proyecto arquitectónico de Autodesk. En A102 se encontraron 1 etiqueta directamente en la lámina y 46 al incluir sus vistas. La preselección de una ventana gráfica marcó su vista en el selector.
- La planta Level 2 produjo 26 etiquetas y un filtro por ID devolvió una sola. La selección nativa de Revit devolvió los 26 IDs de la planta y los 74 IDs al aplicar el alcance de proyecto.
- La prueba WPF con un servicio simulado cubre las categorías, los filtros Y/O, los grupos independientes, la eliminación de duplicados y la conservación de la selección anterior cuando no hay coincidencias.

## MSI combinado para Revit 2023 y 2025 — 0.1.0-preview.19

- Un MSI por usuario instala ambas ediciones de Kebimsky. Se verificaron los 66 archivos embebidos, los dos manifiestos y las huellas SHA-256 de los archivos de cada destino. También se comprobaron las reglas de actualización de los MSI individuales y la detección de la suite anterior.
- La inspección fue estática. Quedan pendientes la instalación, actualización y desinstalación en una cuenta de prueba. WiX emite el aviso WIX1103 al asignar una versión de instalación a cada manifiesto XML.

## Limpieza de etiquetas por reglas — 0.1.0-preview.19

- El núcleo cubre las condiciones alternativas, la combinación de reglas y la importación y exportación JSON. Pasaron 63 de 63 pruebas en .NET Framework 4.8 y .NET 8.
- La comprobación WPF cubre la edición de varias reglas, los filtros, las marcas, la localización y la invalidación de la vista previa con una sesión simulada.
- En Revit 2025.4 pasaron seis comprobaciones en proyectos temporales. Se verificaron etiquetas de habitación, puerta, baranda y multicategoría, la protección al descargar una habitación vinculada y la reversión de un borrado nativo que conservó la habitación.
- Para una comprobación funcional, utilice copias de modelos con etiquetas de elementos y etiquetas espaciales, textos mixtos, vínculos cargados y descargados, y etiquetas fijadas y agrupadas. Compruebe el borrado confirmado y la operación Deshacer.

## Estilos de anotaciones — 0.1.0-preview.16

- Compilaciones `Release.R23` y `Release.R25` contra las API instaladas.
- En Revit 2023.1 y 2025.4, proyectos temporales permitieron verificar el catálogo, la compatibilidad, la reasignación y la conservación después del commit de una cota lineal, una cota NPT, una nota con directriz, una línea de detalle, una región de relleno y una ventana gráfica. En ambos años se comprobaron por separado los avisos por cambio de base de elevación y enmascaramiento. Los proyectos temporales se cerraron sin guardar.
- Comprobaciones WPF con sesión simulada y prueba de carga en dos contextos de la DLL de Revit 2025.

## Carga de ventanas en Revit 2025.4

El error de recurso XAML de `0.1.0-preview.14` se reproduce fuera de Revit al cargar la DLL de producción en dos instancias de `AssemblyLoadContext`. La interfaz se construye correctamente al cargar esa DLL una sola vez. Windows puede resolver el URI del diseño contra una instancia distinta de la que creó la ventana.

`0.1.0-preview.15` toma el diseño de la misma instancia que creó la ventana en ese caso. La comprobación `tools/WpfLoadSmoke` abre las cuatro ventanas de la DLL compilada con dos contextos distintos y comprueba sus controles. Forma parte de la compilación del MSI para Revit 2025. Esta prueba no abre Revit ni modifica un proyecto.

## Categorías y ventana no modal — 17 de noviembre de 2026

`0.1.0-preview.14` añade categoría por regla, selección de origen/destino desde Revit, localización de resultados, filtros combinables y marcas sobre filas visibles. La ventana usa `ExternalEvent`; conserva el lote analizado al navegar, pausa su contexto al cambiar de documento e invalida la aplicación al modificar el modelo. La revisión de posición/referencias/líderes cubre Room Tags e IndependentTags.

- Compilaciones `Release.R23` y `Release.R25`: cero errores y cero advertencias contra las API instaladas.
- Núcleo: 60/60 casos en `net48` y 60/60 en `net8.0`. Se ampliaron las comprobaciones de colisión de nombres entre categorías, categoría desconocida, JSON v1/v2 y notificación de checks.
- Interfaz: 57 comprobaciones con las ventanas WPF reales y una sesión simulada. Se verificaron cascadas de categorías y familias, tomar/cancelar origen y destino, filtros combinados, checks ocultos, localización, pausa/restauración por documento, revisión desactualizada y solicitudes pendientes. También se conservan las verificaciones de limpieza y membretes. Capturas normales y mínimas en `artifacts/element-tools-ui-v14`.
- El proceso `scripts/BuildPackage.ps1` exige pasar las pruebas del núcleo, la interfaz CSV y las herramientas de elementos antes de crear un paquete. Cada MSI se inspecciona sin instalarlo: tablas, destino por año, alcance por usuario, manifiesto y huellas SHA-256 de su contenido. Los informes quedan junto al MSI en `.msi.validation.json`.
- Revit 2027 no se compiló ni se validó para esta entrega. No se ejecutó un cambio sobre un modelo real ni una instalación interactiva del MSI; la compilación y la simulación no equivalen a esa prueba funcional.

Para la comprobación funcional en una copia de un proyecto: abrir la herramienta, cambiar vista/selección y localizar filas sin perder el lote; tomar Room Tags y etiquetas multicategoría; editar un elemento y comprobar el aviso de revisión desactualizada; cambiar/cerrar el documento y verificar la pausa; aplicar un lote pequeño con líderes, deshacer y comprobar posición/referencias. El nombre y los parámetros de una etiqueta multicategoría se leen de la etiqueta o su tipo, no automáticamente del elemento etiquetado.

## Integración de membretes — 14 de noviembre de 2026

La versión `0.1.0-preview.13` incorpora **Kebimsky → Planos → Cambiar membrete**, a partir del código original de MembretesHAL. Se adaptaron los IDs a 64 bits y la lectura de grupos a `GetGroupTypeId`. Mantiene la transferencia exclusiva de casillas Sí/No de Conjunto/Datos, respaldo previo y verificación antes/después del commit con reversión.

- Compilaciones finales Release.R23 y Release.R25: cero errores y cero advertencias.
- 30 comprobaciones de interfaz/respaldo aprobadas: incluye cinco nuevas para búsqueda, bloqueo sin destino, IDs de 64 bits y casillas marcadas/desmarcadas en JSON. Capturas normales y mínimas revisadas en `artifacts/element-tools-ui-v13`.
- Instalación por usuario para 2023/2025 con versiones anteriores respaldadas. Inventario y verificación en `artifacts/installation-preview.13.json`.
- No se inició Revit ni se ejecutó una transferencia real con la DLL integrada. Las pruebas históricas del motor original para 2023 no equivalen a validar la nueva integración en ambos años.

Uso y límites en [MEMBRETES.md](MEMBRETES.md).
## Interfaz simplificada — 14 de noviembre de 2026

`0.1.0-preview.12`: origen y reemplazo visibles en paralelo, condiciones opcionales plegadas (se abren al cargar condiciones existentes), tipos filtrados por familia, resumen legible y motivos de cero cambios. Pasaron 25 comprobaciones de interfaz con servicio simulado, incluidas selección de tipos, resumen y diagnóstico de cero cambios. Se revisaron capturas normales y mínimas en `artifacts/element-tools-ui-v12`. La compilación e instalación para 2023/2025 se registran en `artifacts/installation-preview.12.json`; la ejecución funcional de los cambios dentro de Revit sigue pendiente.
## Ampliación Elementos — 14 de noviembre de 2026

Las comprobaciones siguientes corresponden a las dos herramientas nuevas **Cambiar familia / tipo** y **Limpiar etiquetas ?**, integradas en Kebimsky:

- **Revit 2023 / `Release.R23`:** compilación completada con cero errores y cero advertencias.
- **Revit 2025 / `Release.R25`:** compilación completada con cero errores y cero advertencias, usando la API instalada 25.4.41.14.
- **Núcleo:** 60/60 pruebas aprobadas en `net48` y 60/60 en `net8.0`. Se incluyen diez pruebas nuevas de origen, prioridad, inclusiones Y/O, exclusiones, valores ausentes, normalización Unicode, interrogantes y archivos JSON estrictos.
- **Interfaz:** 21 verificaciones aprobadas mediante `tools/ElementToolsUiSmoke`, con las ventanas XAML reales y un servicio simulado. Se verificaron valores iniciales, generación de vista previa, selección, lectura del texto de controles editables e invalidación por cambios de alcance, condiciones y destino. No hubo errores de binding WPF. Las capturas normales y mínimas de `artifacts/element-tools-ui` se inspeccionaron visualmente.
- **Revit 2027:** no se compiló ni se probó esta ampliación para R27.
- **Integración funcional:** no se ejecutaron estas herramientas dentro de Revit ni se modificaron modelos. Queda pendiente validar cambios y borrados sobre una copia de un proyecto, incluidos vínculos, dependientes, grupos, elementos fijados y restricciones de colaboración.

La versión `0.1.0-preview.11` se recompiló e instaló por usuario para Revit 2023 y 2025 el 14 de noviembre de 2026. Ambas compilaciones finalizaron sin errores ni advertencias. Se verificaron los hashes SHA-256 de los 13 archivos instalados para 2023 y los 7 para 2025, la ruta de cada manifiesto y un único registro del AddInId por año. El informe está en `artifacts/installation-preview.11.json`. Se conservan las carpetas de DLL anteriores; el manifiesto antiguo RevitCsvBridge de 2023 se desactivó con respaldo y el de Kebimsky 2025 se reemplazó con respaldo. No se inició Revit ni se generó un MSI. La prueba funcional dentro de Revit sigue pendiente. Consulte [ELEMENTOS.md](ELEMENTOS.md) para uso, alcance y configuración de ejemplo. Los informes históricos siguientes corresponden a entregas anteriores.

## Kebimsky preview.9 para Revit 2025 — 07/11/2026

- Se compiló y empaquetó la versión renombrada `0.1.0-preview.9`, con MSI `0.1.9`, para Revit 2025. Se generaron la DLL, el ZIP y el MSI por usuario; se instaló manualmente mediante `Install.ps1` para el usuario actual.
- Se ejecutaron 50/50 pruebas del núcleo en .NET 8 y la comprobación de interfaz con modelo simulado. El MSI pasó la validación de su contenido; el informe `.msi.validation.json` acompaña al instalador. La auditoría de vulnerabilidades NuGet no se pudo comprobar durante la generación.
- La ejecución dentro de Revit permanece pendiente. Comprobar el inicio del complemento, la migración de presets sin sobrescribir datos, la lectura de CSV con `.revitcsv.json`, la transición desde instalaciones anteriores y la actualización por año de Revit. Las pruebas automatizadas no sustituyen estas comprobaciones ni la instalación, reparación y desinstalación mediante MSI.
- El código fuente está en `src/Kebimsky/Kebimsky.csproj`, con pestaña **Kebimsky** y herramienta **Parámetros CSV**. El manifiesto y la DLL se llaman `Kebimsky.addin` y `Kebimsky.dll`.
- El archivo acompañante `.revitcsv.json` conserva su nombre y formato. La primera apertura de la herramienta copiará los presets anteriores de `%LOCALAPPDATA%\RevitCsvBridge\Presets` a `%LOCALAPPDATA%\Kebimsky\Presets`, sin sobrescribir archivos existentes, y reintentará una copia interrumpida.

## Entrega preview.8 para Revit 2025 y 2027 — 06/11/2026

- Generadas las DLL, los ZIP con dependencias y los MSI por usuario de `0.1.0-preview.8`, con versión MSI `0.1.8`, para 2025 y 2027.0.1 o posterior.
- Ambas compilaciones del complemento finalizaron con cero errores y cero advertencias. Se ejecutaron 50/50 pruebas del núcleo en .NET 8 y 50/50 en .NET 10, incluidas las identidades de 64 bits. La prueba de interfaz pasó en ambas plataformas y se inspeccionaron imágenes generadas.
- Referencias de compilación obtenidas de los paquetes Nice3point.Revit.Api.RevitAPI/RevitAPIUI de NuGet con firma de repositorio verificada. Se usaron versiones de ensamblado `25.0.0.0` y `27.0.10.0`. El origen y los hashes están en `artifacts/references/<versión>/provenance.json`. Las DLL de Autodesk quedan fuera del contenido distribuido.
- Ambos MSI pasaron verificación de tablas, alcance por usuario, destinos por año, reglas de actualización y bloqueo de downgrade, y comparación SHA-256 de la cabina con el inventario. Cada uno contiene 23 archivos, incluidos seis DLL y `RevitCsvBridge.deps.json`. Se verificaron también los hashes del payload en cada ZIP y la ausencia de componentes MSI compartidos entre los dos años.
- Correcciones durante la generación. Se restaura la plataforma seleccionada antes de limpiar al alternar R25/R27. El comando adapta la propiedad `UiApplication` de Toolkit 2025. La referencia completa a WindowsDesktop resuelve los conflictos MSB3277 descritos en la guía de Autodesk. La inspección MSI acepta carpetas OneDrive y sigue rechazando enlaces simbólicos y uniones de directorio.
- Avisos restantes de las herramientas auxiliares. UiSmoke emite cuatro CS8602 por anotaciones de nulabilidad de DataView.Table, con ejecución correcta. WiX emite WIX1103 por la versión asignada al manifiesto XML, según la política de actualización ya documentada para preview.7.
- Pendientes las pruebas funcionales dentro de Revit, incluida la ejecución de R25 en Revit 2025.5, y la instalación, actualización, reparación y desinstalación en una cuenta de prueba. Los informes están junto a cada MSI en `.msi.validation.json` y los registros en `artifacts/build-logs`.

## Compatibilidad 2023, 2025 y 2027 — cambios del 06/11/2026

- Configuraciones R23, R25 y R27 con dependencias bloqueadas por año y paquetes/instaladores independientes. Se conserva la identidad de actualización del MSI de 2023.
- Lectura, agrupación, ordenación y exportación de identificadores de 64 bits en las API modernas. Los presets y manifiestos aceptan las identidades antiguas y las nuevas. Los valores de parámetros enteros mantienen el rango de 32 bits de la API.
- Se añadió una regresión para identidades de parámetros de 32 y 64 bits, recorrido de presets/CSV e identidades fuera del rango permitido.
- Comprobaciones estáticas realizadas el 06/11/2026. Análisis sintáctico C# con símbolos de las tres versiones, análisis de los cuatro scripts PowerShell, XML/JSON, propiedades MSBuild de R23/R25/R27 y restauración de dependencias. Las referencias de Toolkit fijan como mínimo Revit 2027.0.1 para R27.
- La revisión inicial se realizó sin compilar por instrucción del usuario. Su solicitud posterior autorizó la generación de DLL e instaladores para 2025 y 2027. El empaquetado ejecuta pruebas del núcleo y de interfaz y crea un informe de verificación `.msi.validation.json` junto a cada MSI. La validación dentro de Revit permanece pendiente.
- Al validar, incluir Revit 2025.4 con .NET 8 y 2025.5 con .NET 10, además de 2023 y 2027.0.1 o posterior. Comprobar categorías locales, vínculos y tipos con IDs superiores a Int32.MaxValue, exportación/importación y presets existentes.
- Comprobar también que instalar, actualizar, reparar o desinstalar el paquete de un año conserva el registro y las DLL de los otros años.

## Cambio preview.7: instalador MSI por usuario

- Generador independiente basado en WixSharp y en la plantilla Nice3point 6.3.2. Instala el manifiesto y las DLL para Revit 2023 bajo AppData del usuario actual.
- Versión del MSI independiente de la etiqueta preview; UpgradeCode fijo para futuras actualizaciones, con bloqueo de versiones numéricas anteriores.
- El empaquetado conserva el ZIP y el instalador PowerShell, y produce adicionalmente un MSI SingleUser y su huella SHA-256.
- Las comprobaciones del MSI se realizan sin ejecutarlo sobre la instalación real del usuario. No se cierran las sesiones de Revit ni se modifican sus modelos.
- Ejecutado el 29/10/2026: empaquetado completo de `0.1.0-preview.7`, MSI `0.1.7`, compilación de la DLL y del generador sin errores ni advertencias de C#, 49/49 pruebas del núcleo y prueba de interfaz correctas. Se generaron el paquete, el ZIP y el MSI SingleUser.
- MSI comprobado mediante lectura de sus tablas y extracción de su cabina: 39 archivos, 13 DLL con SHA-256 idénticos al inventario, manifiesto embebido con la ruta relativa de preview.7, alcance por usuario, bit de privilegios limitados, todos los keypaths en HKCU, actualización transaccional, bloqueo de downgrade y cierre/reinicio automáticos desactivados. Informe junto al MSI en `.msi.validation.json`.
- Cinco entradas inválidas rechazadas antes de crear un MSI: versión numérica fuera de rango, DLL alterada, nombre con recorrido de carpetas, archivo extra y manifiesto de otro complemento.
- WiX emite WIX1103 para el `.addin` XML: se le asigna intencionadamente una versión de instalación para reemplazar el manifiesto sin versión de instalaciones PowerShell anteriores. No se crean parches MSP; la distribución utiliza MSI completos con major upgrade. La reparación y la adopción de instalaciones anteriores permanecen en la prueba de cuenta estándar indicada abajo.
- Pendiente de comprobación en una cuenta estándar o máquina de prueba: primera instalación sin UAC, adopción de una instalación PowerShell, actualización a una versión superior, rechazo de downgrade, reparación y desinstalación conservando presets. Cerrar Revit antes de actualizar o desinstalar.

## Cambio preview.6: selección de modelo y vínculos

- Fuentes seleccionables con casillas: modelo activo y vínculos directos, incluidos los descargados como no disponibles. Las fuentes se resuelven nuevamente al analizar/exportar para detectar cambios o descargas.
- Un CSV/JSON por identidad de modelo, con identidades de elemento y unidades propias. Las instancias repetidas del vínculo se deduplican. Los métodos de importación siguen exigiendo el documento activo anfitrión.
- Ocho grupos de pruebas nuevos (49 en total) cubren IDs coincidentes en modelos diferentes, selección de fuentes, duplicados, archivos vacíos, unidades por modelo, filtros, parámetros incompatibles e importación en el origen correcto.
- Prueba de interfaz con modelo activo, vínculo cargado y vínculo descargado: selección predeterminada, Todos/Ninguno, categorías por fuente, invalidación, vista previa combinada y vínculo sin anfitrión. Se conserva la prueba del interruptor de validación de importación.
- Pendiente dentro de Revit: cargar preview.6, comparar recuentos con un vínculo real repetido, revisar descargados/anidados y completar exportación desde el vínculo → abrir el RVT de origen → importar. Confirmar también el estado de solo lectura de los parámetros obtenido por la API del vínculo; las pruebas simuladas no sustituyen esta verificación.

## Cambio preview.5: validación opcional al importar

- Interruptor **Validar cambios desde la exportación**, activado al abrir la ventana. Alternarlo invalida el plan anterior y requiere generar otra vista previa.
- Ocho casos nuevos del núcleo (41 en total) cubren modo estricto por defecto, sobrescritura opcional desde el CSV, igualdad con el valor actual, vacíos, valores esperados de la vista previa, parámetros de solo lectura, identidades/propietarios y conflictos de tipo.
- La prueba de interfaz alterna el interruptor real activado/desactivado/activado sobre un modelo simulado con cambios posteriores a la exportación. Verifica la invalidación, el valor **Actual**, las condiciones para aplicar y los enlaces WPF. Genera capturas en tamaño normal y mínimo para ambos estados.
- La comprobación de cambios posteriores a la vista previa permanece activa en `RevitModelService.ValidateChange` independientemente del interruptor.
- Ejecutado el 23/10/2026: 41/41 casos correctos en .NET Framework 4.8 y .NET 10, compilación `Release.R23` sin errores ni advertencias y prueba de interfaz satisfactoria sin errores de enlaces. Inspeccionadas las capturas de ambos modos; el tamaño mínimo se ajustó para mantener visibles las tablas y los botones.
- Pendiente en Revit: reiniciar para cargar preview.5 y comprobar una importación en ambos modos contra el modelo real. Las pruebas con el gateway simulado no escriben en Revit.

## Ejecutado

- Compilación `Release.R23`, .NET Framework 4.8, contra `RevitAPI.dll` y `RevitAPIUI.dll` instaladas, versión de archivo 23.1.50.23: sin errores ni advertencias.
- 33 casos del núcleo: CSV estricto, Unicode, comillas y saltos, filtros anidados, tolerancia numérica, columnas/filas reordenadas, valores tipados, nulos/vacíos, límites, duplicados, manifiestos y presets inválidos, modelo incorrecto, datos obsoletos, conflictos de tipo, escritura de archivos con restauración ante fallo y ciclo sin cambios.
- Ejecución de los 33 casos con runtimes .NET Framework 4.8 y .NET 10.
- Interfaz real XAML/ViewModels con gateway simulado: vista previa exporta solo las filas filtradas; importar muestra un cambio sin escribir; cambiar archivo o política invalida el plan; sin errores en la traza de enlaces WPF.
- Inspección visual de Exportar e Importar a tamaño normal. Las capturas de `artifacts/ui-check` contienen datos ficticios.

## Pendiente en Revit 2023

El 22/10/2026 se detectó en los diarios de Revit el aviso `TaskDialog_External_Tools_Add_In_Assembly_Not_Found` para la versión preview.1. El archivo estaba presente y era legible mediante las API de Windows; el lector oficial RevitAddInUtility 2023 también interpretaba correctamente el manifiesto. Esto no confirma la causa del rechazo dentro del proceso de Revit. La versión preview.2 cambia la instalación a la carpeta de complementos con una ruta relativa y agrega registros de arranque. El diario `journal.0388.txt` confirma que preview.2 cargó y creó el botón a las 17:44 del 22/10/2026; el registro de la herramienta confirma «Cinta registrada».

Esa sesión reveló además un fallo de RevitLookup 2023.1.0.0. Se verificó que usa `Nice3point.Revit.Extensions.RibbonExtensions`, mientras nuestra dependencia 2023.5.5 define `Nice3point.Revit.Extensions.UI.RibbonExtensions` sin redirección del tipo antiguo. Preview.3 elimina esta dependencia y crea la cinta con la API nativa. Queda pendiente comprobar la convivencia efectiva de preview.3 y RevitLookup al reiniciar; el éxito de carga de preview.2 no sustituye esa comprobación. Tampoco se ha validado aún exportación/importación contra un modelo real.

La compilación y las pruebas del núcleo no sustituyen estas comprobaciones de integración:

1. Abrir una copia de un RVT guardado. Confirmar carga, pestaña y botón. Abrir/cerrar la ventana varias veces.
2. Exportar dos categorías con parámetros de instancia y tipo: texto, entero personalizado, sí/no, longitud y área. Reimportar sin editar: cero cambios.
3. Cambiar una marca, un número y un sí/no en el CSV. Revisar la vista previa, aplicar y comprobar la propiedad en Revit. Deshacer: se recuperan todos los valores.
4. Probar dos parámetros de igual nombre y distinto GUID. Solo debe modificarse la identidad exportada.
5. Exportar varias instancias del mismo tipo y proponer valores incompatibles. Debe bloquearse. Proponer el mismo valor en todas: una escritura y contador de impacto correcto.
6. Modificar un valor después de exportar: con el interruptor activado debe bloquearse; desactivado debe mostrar el valor actual y permitir el propuesto. Comprobar que una celda vacía conserva el valor actual cuando no está marcada la opción de borrar. Borrar el elemento, cambiar su tipo o modificar el modelo después de la vista previa debe seguir bloqueando en ambos modos.
7. Cambiar unidades de proyecto después de exportar y mantener el archivo original. Importar sin editar: cero cambios. Editar una longitud usando la unidad original: resultado correcto.
8. Probar parámetros de fórmula, grupos y elementos de otro propietario en una copia colaborativa. Cualquier fallo debe revertir toda la operación, con un mensaje comprobable.
9. Un actualizador de modelo que altere un valor durante Commit debe impedir confirmar el grupo de importación.
10. Guardar/exportar/importar un preset en otro proyecto. Exigir revisión de parámetros locales; rechazar compartidos ausentes o correspondencias ambiguas.
11. Probar un modelo grande con categorías acotadas; revisar tiempo, memoria y capacidad de uso. La API de Revit no se ejecuta en segundo plano.

Se conserva una política conservadora de reversión ante cualquier advertencia nueva de Revit. No se ha probado convivencia con todos los complementos ya instalados; .NET Framework comparte dependencias dentro del proceso de Revit.
