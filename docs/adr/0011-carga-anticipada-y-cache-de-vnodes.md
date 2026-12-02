# 0011 — Carga anticipada del primer panel; el listado en macOS depende de los vnodes vivos

**Estado:** aceptada · 2026-12-02 · resuelve el arranque. El primer render de 100 000 entradas sigue abierto (`PLAN.md` §4).

## Contexto
Al cerrar M2 tres presupuestos fallaban o quedaban en el límite. `ListAndSort100k` medía 147 ms (presupuesto 140).
Navegar a render medía 190–222 ms (presupuesto 200) y arrancar abriendo 100 000 entradas, 435–504 ms (presupuesto
400). El listado de M1, sin tocar, había pasado de 94 a ~120 ms.

## Lo que se midió
Se midió en C, sin .NET, sobre las mismas 100 000 entradas en macOS con Apple Silicon. Se midió en tres estados:

| Variante | Recién creado | Uso normal (M2) | Sin vnodes vivos (primera visita) |
|---|---|---|---|
| `getattrlistbulk` con los atributos de `BulkAttributeDirectoryReader` | ~92 ms | ~116 ms | ~220–245 ms |
| `getattrlistbulk` solo nombre y tipo | ~84 ms | ~105 ms | ~218 ms |
| `readdir` sin metadatos | ~41 ms | ~41 ms | ~44 ms |
| `readdir` + `fstatat` en 4 / 8 / 12 hilos | — | 108–121 / ~129 / ~146 ms | — |

- **Lo que decide es si los archivos de ese directorio tienen vnodes vivos**, no si la tabla está llena. Con la tabla
  llena (`kern.num_vnodes` = `kern.maxvnodes` = 263 168) `getattrlistbulk` midió ~95 ms justo después de que `stat`
  tocara los archivos, y ~230 ms tras recorrer un árbol grande que los desalojó.
- **`getattrlistbulk` no deja vnodes vivos bajo presión.** Repetido, sigue en ~230 ms. `stat` sí los deja: su primera
  pasada cuesta 350–680 ms, y las siguientes ~65–125 ms.
- **~230 ms es entonces el número de primera visita** a un directorio grande en cualquier máquina con uso.
- **El lector administrado no es el cuello de botella.** Agrega pocos ms sobre la llamada al kernel. El tamaño del
  buffer y el conjunto de atributos apenas cambian el resultado.
- **`getattrlistbulk` paga por cada vnode, aun pidiendo solo nombre y tipo.** `readdir` no paga ese costo y no le afecta
  el estado de la caché.
- **`fstatat` en paralelo no mejora a `getattrlistbulk`** y empeora con más de 4 hilos. En primera visita es peor.
- **`readdir` y `getattrlistbulk` sobre el mismo directorio se serializan.** Lanzados a la vez, `readdir` termina
  después del otro (~275 ms).
- **La subida de 94 a ~120 ms entre M1 y M2 no fue del código.** Fue el estado de los vnodes de ese directorio.

## Decisión
1. **El panel izquierdo empieza a listar en `Main`**, antes de construir la ventana. Lo hace
   `PanelViewModel.LoadEarly`, mientras Avalonia arranca. `LoadEarly` no toca estado observable, así que es seguro antes
   de que corra el hilo de UI.
   - La primera navegación al mismo path, con el mismo orden y filtro, adopta ese trabajo.
   - Cualquier otra navegación lo cancela y libera lo que traiga.
2. **Los números de presupuesto se reportan indicando el estado de los vnodes.** Un benchmark sobre un directorio
   recién creado o recién tocado mide el mejor caso y no sirve para declarar que se cumple.

## Abierto: listado en primera visita (resuelto en ADR 0012: nombres primero)
La única palanca con margen es **`readdir` primero y metadatos después**: ~44 ms hasta tener nombres y tipos, haya o no
presión de vnodes. Tiene costo de producto, así que la decisión es del usuario:
- los ocultos por bandera (`UF_HIDDEN`, no los de punto) aparecerían y luego desaparecerían;
- ordenar por tamaño o fecha, y el resumen, esperarían a los metadatos;
- probablemente cambia el contrato del puerto, porque un listado tendría que llegar en dos fases.

## Resultado (macOS, R2R composite)
| Medida | Recién creado | Sin vnodes vivos | Presupuesto |
|---|---|---|---|
| Benchmark `List100k` | 94–99 ms | ~232 ms | 200 ms |
| Benchmark `ListAndSort100k` | 115–121 ms | ~257 ms | 140 ms |
| App: navegar a render | 160–176 ms | 300–395 ms | 200 ms |
| App: arranque con 100 000 entradas | 290–302 ms (en frío, 358) | 345–440 ms | 400 ms |
| App: arranque en el home | ~281 ms (antes ~315) | — | 400 ms |
