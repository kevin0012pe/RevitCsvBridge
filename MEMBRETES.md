# Cambiar membrete conservando casillas

En **Kebimsky → Planos → Cambiar membrete**, seleccione un cuadro de rotulación colocado y elija otra familia y tipo cargados. Puede seleccionar el membrete antes de pulsar el botón o señalarlo cuando Revit lo solicite.

La herramienta conserva las casillas **Sí/No de ejemplar** de los grupos **Conjunto** y **Datos**, incluidas las desmarcadas. Muestra el plano, el origen y el número de casillas. Busque el destino y pulse **Cambiar y conservar datos**.

Antes de modificar crea un JSON en `%LOCALAPPDATA%\Kebimsky\Membretes\Respaldos`. Si no puede guardarlo, no inicia el cambio. Es un registro de los valores, no una copia del proyecto ni un restaurador automático.

Comprueba los valores antes y después del commit, el plano propietario, la posición, la rotación y el anclaje. Si faltan campos, son ambiguos, no son compatibles o no conservan el valor esperado, revierte la operación. Una operación completada permite un solo Deshacer. No guarda ni sincroniza el proyecto.

El alcance sigue el de la herramienta de membretes de la que se partió (ese código no está en este repositorio): un membrete por operación, únicamente casillas de Conjunto y Datos. Otros grupos, textos, números y parámetros de tipo/plano/proyecto no se transfieren. No carga familias ni crea parámetros. Los grupos de Revit no se editan.

La integración utiliza identificadores de 64 bits para Revit 2025 y la API de grupos `GetGroupTypeId`, conservando compatibilidad con Revit 2023. El módulo está en `src/Kebimsky/TitleBlocks`; se compila dentro de `Kebimsky.dll` y usa el registro existente de Kebimsky.

Las compilaciones y las pruebas de ventana, búsqueda y respaldo se verifican en esta integración. Las pruebas históricas del motor independiente para Revit 2023 están en la carpeta original; no sustituyen una nueva prueba funcional del botón integrado en un proyecto de Revit 2023/2025.
