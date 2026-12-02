# 0012 — Nombres primero en directorios grandes

**Estado:** aceptada · 2026-12-02 · sigue a ADR 0011. Cambia el contrato a 0.2 (aditivo).

## Contexto
ADR 0011 midió que en macOS, en la primera visita a un directorio grande, `getattrlistbulk` cuesta ~230 ms por cada
100 000 entradas, aun pidiendo solo nombre y tipo. Leer solo los nombres no paga ese costo por inodo.

## Decisión
1. **Contrato.** `IFileSystemProvider.ListNamesAsync` tiene una implementación por defecto que devuelve el listado
   completo, así que un plugin no tiene que implementar nada.
   - Las entradas sin metadatos llevan `FileEntryAttributes.MetadataPending`, y el listado, `HasPendingMetadata`.
   - Es un cambio aditivo: `ContractVersion` pasa a 0.2. No se agregó ningún caso a `ListResult`.
2. **Proveedor local.**
   - En macOS y Linux lee con `FileSystemEnumerator`, solo `FileName` e `IsDirectory`, sin tocar `Attributes`. El tipo
     sale del dirent; solo los enlaces y los tipos desconocidos hacen `stat`.
   - Los nombres con punto se marcan ocultos.
   - En Windows los metadatos vienen gratis con la enumeración, así que `ListNamesAsync` es el listado completo.
3. **Panel.** Cada navegación pide primero los nombres. Se muestran como primer vistazo solo si se cumplen las tres:
   - hay al menos `ProvisionalMinimum` (10 000) entradas;
   - el orden es por nombre o extensión;
   - faltan metadatos.

   Si no, en el mismo trabajo del pool se pide el listado completo y se muestra solo ese, sin parpadeo en carpetas
   normales.
   - En el primer vistazo, tamaño y fecha quedan en blanco.
   - Luego `ListAsync` reemplaza el listado entero, sin unir entrada por entrada. El cursor se conserva por nombre, y un
     orden o filtro cambiado entretanto se vuelve a aplicar.
   - Una navegación nueva descarta el listado completo que llegue tarde.
4. **Una lectura a la vez por directorio.** `readdir` y `getattrlistbulk` sobre el mismo directorio se serializan en el
   kernel: lanzados juntos, los nombres llegan después del listado completo. Por eso las dos fases van una tras otra.
   Por la misma razón, al arrancar, el panel derecho espera a que el izquierdo complete.
5. **`TieredCompilationQuickJit=false`** en `Host`. QuickJit solo afecta al código que R2R no precompiló, y el orden
   pasa por código así.
   - **Con QuickJit activo:** las primeras ~5 ordenaciones de 100 000 nombres en una sesión tardaron 36, 68, 38 y
     38 ms, y después se estabilizaron en ~20 ms.
   - **Con `TieredPGO=0`:** no cambió nada, así que no es la instrumentación de PGO.
   - **Sin QuickJit:** ~20 ms desde la primera vez, y el arranque no cambia (268–286 ms en ambos casos).

## Costos aceptados
- **Ocultos por bandera** (`UF_HIDDEN` en macOS, sin punto inicial): en un directorio grande aparecen en el primer
  vistazo y desaparecen al completar.
- **El listado completo llega ~70 ms más tarde que con una sola fase.**
- **Ordenar por tamaño o fecha** usa una sola fase: no hay primer vistazo.
- **Cambiar el orden o el filtro durante el primer vistazo** muestra un frame en el orden viejo, ya con metadatos,
  antes de reordenar.
- **Los directorios chicos se leen dos veces por navegación** (nombres y completo). En disco local es despreciable.
  En montajes de red no está medido y podría duplicar la latencia.
- **Un sistema de archivos que no informa el tipo en el dirent** obliga a un `stat` por entrada en la pasada de
  nombres. No está medido.

## Presupuesto
El presupuesto "< 200 ms hasta primer render" de `PLAN.md` §4 mide el **vistazo con nombres**: es lo que el usuario ve
primero. La aserción pasa a `NamesAndSort100k`, con los mismos 140 ms derivados que antes tenía `ListAndSort100k`
(200 ms menos ~35 ms de presentar y dibujar y ~20 ms de sobrecosto de la app; ADR 0009).
`List100k` y `ListAndSort100k` se siguen corriendo y se informan, sin presupuesto: el listado completo llega después
del primer frame y su tiempo depende de los vnodes (ADR 0011), así que en un runner nuevo mediría siempre el mejor caso.

## Resultado (macOS, R2R composite, 100 000 entradas, primera visita: sin vnodes vivos)
| Medida | Antes (ADR 0011) | Ahora | Presupuesto |
|---|---|---|---|
| App: navegar a render | 300–395 ms | **99–103 ms** (nombres) | 200 ms |
| App: navegar a listado completo | 300–395 ms | 378–389 ms | — |
| Benchmark `NamesAndSort100k` | — | 72,5 ms | 140 ms (derivado) |
| Benchmark `ListAndSort100k` (completo) | ~257 ms | ~258 ms | ninguno (informativo) |
| App: arranque con 100 000 entradas, sin caché | 345–440 ms | ~430 ms, igual que con un directorio vacío (397–433 ms) | 400 ms |
| App: arranque con 100 000 entradas, caché caliente | 290–302 ms | 268–289 ms | 400 ms |

Con la caché fría, el arranque paga la carga de la propia app, no el listado.

## Abierto
- **Linux:** debería ganar igual, porque el lector completo hace un `stat` por entrada. No está medido.
