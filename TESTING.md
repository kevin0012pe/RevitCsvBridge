# Comprobación de la primera versión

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
