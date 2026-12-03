# 0009 — Orden y filtro de paneles, y qué cultura manda

**Estado:** aceptada · 2026-12-02

## Contexto
El panel ordena por nombre en orden natural (`file2` antes que `file10`), sin distinguir mayúsculas y según la cultura
(`ñ` después de `n` en español). También ordena por extensión, tamaño y fecha, con las carpetas primero también en
descendente. Además filtra ocultos y aplica un patrón (`*.cs` o texto). Todo eso cuenta dentro del presupuesto de
200 ms hasta el primer render (§4).

Mediciones sobre 100 000 nombres, es-ES, Apple Silicon de 12 núcleos:

| Variante | IgnoreCase | IgnoreCase + NumericOrdering |
|---|---|---|
| `CompareInfo.Compare` en un hilo | ~105 ms | ~245 ms |
| Ordinal (sin cultura; referencia, no válida) | 28 ms | — |
| Claves de ordenación en un hilo | ~100 ms | ~86 ms |
| Ordenar en paralelo por bloques + mezcla | ~20 ms | ~67 ms |
| **Claves en paralelo + orden en paralelo por bytes + mezcla** | **16 ms** | **31 ms** |

## Decisión
1. **Vista, no copia.** `SortedView` es una permutación del `DirectoryListing`: índice de fila → índice del listado. El
   listado no se toca.
2. **Claves de ordenación ICU en paralelo.** `CompareInfo.GetSortKey(span, span, opciones)` produce una clave por
   nombre, en búferes del pool por bloque. Después se ordena por bytes con un comparador `struct`: bloques en paralelo
   y mezcla por pares en paralelo. Hay una llamada a ICU por nombre, no una por comparación.
3. **Particionar antes de ordenar.** El mismo recorrido que filtra separa carpetas y archivos, y cada grupo se ordena
   por su lado, así el comparador no consulta el tipo. Antes de particionar, el orden completo medía ~38 ms en proceso
   (decodificar 2 ms, claves 11 ms, ordenar ~25 ms). Particionar no dio una mejora medible, pero el comparador queda
   más simple.
4. **Desempates deterministas.** Columna, luego nombre ascendente, luego índice del listado.
5. **Fuera del hilo de UI, en un solo trabajo.** Listar y ordenar corren juntos en el pool, sin pasar por el hilo de UI
   entre los dos. El panel descarta los resultados que una navegación o un reordenamiento posterior dejó obsoletos. Un
   listado viejo se desecha cuando terminan todos los ordenamientos que todavía lo leen.
6. **El patrón filtra archivos, nunca carpetas**, para que se pueda seguir navegando con un filtro puesto. Es un glob si
   tiene `*` o `?`, y si no, una subcadena. No distingue mayúsculas, con plegado invariante.
7. **Cultura.** El orden, los números, las fechas y los tamaños siguen el **formato regional del SO**
   (`CurrentCulture`). El idioma de la interfaz es una elección aparte (`CurrentUICulture` o el selector; desde el ADR 0029, lo
   elegido en el selector se recuerda). Así lo hacen
   Finder y el Explorador. Cambiar de idioma no reordena ni reformatea los paneles, solo cambia los textos.
8. **Tamaños** con la convención del SO: base 1024 en Windows, 1000 en macOS y Linux. Bajo la unidad se muestran bytes
   con plural CLDR.

## Resultados y estado del presupuesto (macOS, R2R composite, 2026-12-02)
- Benchmark `ListAndSort100k`: **147 ms**, contra un presupuesto derivado de **140 ms** (200 ms menos ~60 ms de frame).
  **No cumple.**
- `List100k` medía 94 ms en M1 y hoy mide 116–125 ms. El código de M1 sin tocar, medido hoy en la misma máquina, da
  120 ms, así que la subida es del estado de la máquina (los vnodes vivos del directorio, ADR 0011) y no una regresión del código. El orden suma ~27 ms.
- En la app real, navegar a render sobre 100 000 entradas da **190–222 ms** (mediana ~205 ms). **Está en el límite de los
  200 ms.** Por fases: listar 130–140 ms, ordenar 22–46 ms (ruidoso: compite por los núcleos), presentar ~5 ms y frame
  ~30 ms. Dentro de la app, listar y ordenar cuesta ~20 ms más que en el benchmark.
- Al arrancar, los dos paneles ya no listan en paralelo: primero el izquierdo y su frame, después el derecho. Abrir un
  directorio de 100 000 entradas bajó de ~600 a 435–504 ms. El home sigue en ~315 ms.

El presupuesto no se sube (`CLAUDE.md`). **Seguimiento en ADR 0011:** la subida del listado viene de si el directorio tiene
vnodes vivos en macOS, no del código. El arranque quedó resuelto; el primer render en primera visita sigue abierto.
