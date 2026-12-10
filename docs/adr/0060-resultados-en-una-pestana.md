# 0060 — Los resultados de una búsqueda en una pestaña propia

**Estado:** aceptada · 2026-12-10 · M6

## Contexto

El usuario pidió el *Feed to listbox* de Total Commander: llenar un panel con lo que encontró la búsqueda (ADR 0059),
para marcar, copiar, mover, ver o borrar los resultados como si estuvieran en una carpeta. Pidió una diferencia: que no
reemplace el panel actual, sino que abra **otra pestaña** con la lista.

Dos hechos del código deciden el diseño:

- **El panel identifica cada entrada por su nombre.** Las marcas, los tamaños de carpeta y el cursor usan el nombre
  como clave. Una búsqueda puede traer dos `b.zip` de carpetas distintas.
- **Toda ruta se armaba como «carpeta del panel + nombre».** Había 9 sitios en `PanelViewModel`, además de los de las
  operaciones y el arrastre. Los resultados viven en muchas carpetas, y a veces en varios sistemas de archivos.

## Decisión

### 1. Una ubicación virtual que solo se lista: `found:///N`

- `FoundFileSystem` (en `Operations/Search`) es un `IFileSystemProvider` de solo lectura. `found:///3` lista lo que
  encontró la tercera búsqueda enviada a una pestaña.
- No implementa escritura ni vigilancia. Por eso el panel no lo acepta como destino ni lo vigila, sin casos especiales:
  esas dos cosas ya se deciden por las interfaces del proveedor.
- La app lo registra en el catálogo la primera vez que se usa (`FoundFiles.Ensure`). No es un adaptador (invariante 5):
  no toca ningún disco; es una lista de entradas que viven en los otros sistemas de archivos.
- Al ser una ubicación más, las pestañas, el historial (Atrás y Adelante), el orden, el filtro, el tecleo de búsqueda y
  la recarga funcionan como en cualquier carpeta.

### 2. Cada entrada se lista con su ruta completa

- El nombre de la fila es la dirección de la entrada tal como la muestra la barra de ruta (`/top/v1.2/b.zip`,
  `sftp://servidor/…`). Así dos archivos con el mismo nombre no chocan, y es lo que hace Total Commander.
- Una entrada encontrada dos veces (lugares que se solapan, como `/top;/top/src`) se lista una sola vez.
- Lo oculto que la búsqueda encontró se muestra siempre, aunque el panel tenga apagado «Archivos ocultos».
- `FileNameExtension` ahora mira solo la última parte de una ruta: en `/top/v1.2/Makefile`, `2/Makefile` no es una
  extensión. Ningún nombre leído de una carpeta lleva `/`, así que los listados normales no cambian.

### 3. Una sola costura para la ruta real: `PanelViewModel.EntryPath`

- Todo lo que actúa sobre una fila pide su ruta a `EntryPath(nombre)`: la selección, F3, Intro, medir carpetas y el
  arrastre. En una carpeta normal es «carpeta + nombre»; en resultados, la ruta real que guarda la lista.
- Las operaciones reciben rutas reales, nunca `found://`. Copiar, mover, borrar, empaquetar, deshacer y arrastrar hacia
  Finder no saben que el origen era una lista.
- «¿Se puede borrar o mover de aquí?» se pregunta ahora al sistema de archivos de la entrada, no al del panel.
- `PanelViewModel.Place` es la carpeta real que representa el panel: la suya o, en resultados, la carpeta donde empezó
  la búsqueda. La usan una búsqueda nueva, los favoritos, las pestañas guardadas y el destino que se ofrece al copiar.

### 4. Cada listado vuelve a preguntar por cada entrada

- `ListAsync` pide `StatAsync` de cada entrada a su proveedor, hasta 8 a la vez (el mismo ancho que la búsqueda). Es una
  consulta por entrada en cada listado, no dos: el panel no hace aquí su primera pasada de solo nombres.
- Lo que ya no existe no se lista. Tras F8 o F6 el panel se recarga y esas filas desaparecen. Una lista guardada tal
  cual mostraría archivos que ya no están, que es el error de corrección que `CLAUDE.md` prohíbe con las cachés.
- Nada de lo encontrado se guarda en disco.

### 5. Qué hace cada tecla en la pestaña de resultados

| Acción | Resultado |
|---|---|
| F3, F5, F6, F8, empaquetar, arrastrar | Actúan sobre los archivos reales |
| Intro sobre una carpeta o un archivo comprimido | Entra en la carpeta real; Atrás vuelve a los resultados |
| `..` o Retroceso | Sale a la carpeta donde empezó la búsqueda |
| Alt+F7 | Busca desde la carpeta donde empezó la búsqueda |
| F5/F6 desde el otro panel | Ofrece como destino la carpeta donde empezó la búsqueda, no la lista |
| F7 (carpeta nueva), Mayús+F6 (renombrar), soltar encima | Rechazado: «ubicación de solo lectura» |

### 6. La pestaña y lo que se guarda

- El botón **Abrir en pestaña** de la ventana de búsqueda detiene la búsqueda si sigue corriendo, cierra la ventana y
  abre una pestaña junto a la activa. La pestaña de origen conserva su carpeta.
- El título de la pestaña es «Búsqueda: *patrón*» (clave `search.tab`).
- Con el lado ya en su máximo de pestañas (ADR 0041), la lista se abre en la pestaña activa; Atrás vuelve a donde estaba.
- **Las pestañas guardadas** anotan la carpeta donde empezó la búsqueda, no la lista: al reiniciar, la pestaña vuelve
  como esa carpeta. Los favoritos también guardan esa carpeta.
- Se conservan las últimas 16 listas. Una más vieja, o un `found://` escrito a mano que no existe, se lista como «no
  encontrada», igual que una carpeta borrada; nunca es una excepción. Una pestaña así no se guarda ni se puede agregar a
  favoritos, porque ya no tiene carpeta real a la que volver.
- **Dos resultados con el mismo nombre hacia un mismo destino** (marcar los dos `b.zip` y F5 o F6) preguntan el conflicto
  de siempre antes de reemplazar. Solo una lista de resultados puede producir ese caso, y tiene prueba.

## Alternativas descartadas

- **Reemplazar el panel activo, como Total Commander.** El usuario pidió lo contrario, y así no se pierde la carpeta.
- **Un modo especial dentro del panel** (una lista fija en vez de un listado). Habría que tratar aparte el historial, la
  recarga, el orden y las pestañas. Como ubicación virtual, todo eso ya funciona.
- **Un proveedor que reenvíe lecturas y escrituras a los reales.** Las operaciones verían rutas `found://`, y deshacer,
  mover como renombrado y los conflictos tendrían que traducirlas de vuelta. Con la costura ven rutas reales siempre.
- **Mostrar solo el nombre del archivo y la carpeta en otra columna.** El panel identifica por nombre; dos `b.zip`
  chocarían. Queda como mejora posible con una clave distinta por fila.
- **Guardar tamaño y fecha de la búsqueda para no volver a preguntar.** Habría dos fuentes de verdad, y la recarga
  necesita preguntar de todos modos.

## Consecuencias

- **Costo del listado:** una consulta por entrada. En disco local es rápido; en un servidor remoto son tantos viajes
  como resultados, a razón de los que el servidor admita a la vez. No se midió con listas grandes en un servidor.
- **La columna Nombre queda angosta** para rutas largas: hay que ensancharla o leer el final recortado.
- **La barra de ruta muestra `found:///N`**, que es una dirección válida pero no dice nada al usuario.
- **Renombrar en la lista y crear carpetas** quedan fuera en esta versión.
- **La lista no se actualiza sola:** no vigila las carpetas de sus entradas. Se pone al día al recargar (⌘R o Ctrl+R) y
  después de cada operación hecha desde ella.
- Pruebas: 7 del proveedor (`FoundFileSystemTests`), 11 con la ventana real (`FoundTabTests`, una sobre el disco real) y
  los casos de rutas en `FileNameExtensionTests`. No se probó a mano en la app real.
