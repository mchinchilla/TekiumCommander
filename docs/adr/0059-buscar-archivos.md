# 0059 — Buscar archivos (Alt+F7): nombre y texto, recorrido directo en paralelo

**Estado:** aceptada · 2026-12-09 · M6

## Contexto

El usuario pidió una búsqueda «seria en cuanto a rendimiento», como la de Total Commander (*Find Files*, Alt+F7).

- La app no tenía búsqueda de archivos, solo la búsqueda al teclear dentro de un panel (ADR 0026).
- `PLAN.md` §2 fija que hasta M7 la búsqueda es **recorrido directo**: `IFileIndex` sigue siendo solo un puerto.
- Nunca se cachea un listado en disco.

## Decisión

### 1. Qué busca

- **Nombre**, como el campo *Search for* de Total Commander (`NameMatcher`, en `Core`):
  - comodines o texto, varios separados por `;` (`*.zip;*.7z`);
  - lo que va después de `|` queda fuera (`*.cs | *Tests.cs`);
  - vacío, `*` o `*.*` acepta cualquier nombre, también uno sin punto, como en Total Commander;
  - opcionalmente, una expresión regular sobre el nombre;
  - sin distinguir mayúsculas.
- **Texto dentro de los archivos**, opcional (`ContentMatcher`, en `Core`):
  - con o sin distinguir mayúsculas, solo palabras completas, o una expresión regular;
  - «archivos que NO contienen el texto»;
  - en UTF-8 (marcado por omisión), UTF-16 LE o ANSI (Latin-1), uno o varios a la vez.
  - Con texto, las carpetas no son resultados. Sin texto, una carpeta cuyo nombre coincide sí lo es.
- **Dónde:** la carpeta del panel activo, o varias separadas por `;`, en cualquier sistema de archivos que tenga
  proveedor (disco, servidor SFTP, dentro de un archivo comprimido).
  - Profundidad: todas las subcarpetas, solo la carpeta, o de 1 a 9 niveles.
- **Los enlaces no se siguen ni se entran,** igual que al medir carpetas (ADR 0057). Así un enlace a un padre no hace
  un ciclo.

### 2. El texto, por partes

- El archivo se lee de a 128 KB y se decodifica de a 16 KB por codificación. Un carácter partido entre dos lecturas se
  recompone (`Decoder`).
- Entre lecturas se conservan los últimos `largo + 1` caracteres. Así una coincidencia partida se ve entera y «palabra
  completa» conoce el carácter de antes.
- **Texto simple:** búsqueda vectorizada en el span. Sin distinguir mayúsculas usa `SearchValues<string>` con
  `OrdinalIgnoreCase`, que vale para cualquier idioma.
- **Expresión regular:**
  - va línea por línea: solo se evalúan líneas completas y la incompleta pasa a la lectura siguiente;
  - de una línea más larga que 64 K caracteres (un archivo minificado) se conservan los últimos 64 K. Antes de soltar el
    inicio, la parte de la línea que hay en memoria se evalúa, así que no se pierde nada. Lo que se conserva se solapa
    con ella, de modo que una coincidencia cortada también se ve entera;
  - usa `RegexOptions.NonBacktracking`, así que un patrón hostil no puede colgar la búsqueda;
  - lo que ese motor no admite (referencias hacia atrás, *lookarounds*) se informa como patrón no válido;
  - un patrón que no se puede analizar es una respuesta (`ContentPatternInvalid`, `NamePatternInvalid`), no una
    excepción. `Regex` no tiene `TryParse`, así que el `catch` está en un solo lugar y comentado.
- Al encontrar el texto se deja de leer el archivo.

### 3. El recorrido (`FileSearch`, en `Operations`)

- **Varias carpetas a la vez:** un canal de carpetas pendientes y tantos hilos como acepte el proveedor
  (`MaxConcurrentTransfers`), hasta **8**.
  - Más hilos pierden tiempo compitiendo en el kernel. En macOS (Apple Silicon, 14 núcleos, árbol en caché), 4 200
    carpetas se listan así:

    | Hilos | Tiempo |
    |---|---|
    | 1 | 289 ms |
    | 6–8 | ~95 ms |
    | 12 | 138 ms |
    | 14 | 168 ms |
- **El listado completo, no «solo nombres»** (ADR 0012):
  - en Unix, la lectura de solo nombres informa un enlace a carpeta como carpeta, porque su tipo sale de seguirlo. La
    búsqueda entraría en él, y un enlace al padre no terminaría. Una prueba sobre el disco real lo demuestra: con
    `ListNamesAsync` encuentra lo que hay detrás del enlace;
  - en un árbol en caché, los dos cuestan lo mismo: 93–112 ms contra 89 ms para 4 200 carpetas.
- **El nombre se compara desde los bytes del listado,** decodificados en la pila. Un nombre que no coincide no asigna
  nada. Solo una subcarpeta o un resultado crean su ruta.
- **Con texto,** los archivos candidatos de una carpeta se leen después de soltar su listado.
- **Ninguna excepción por E/S:**
  - una carpeta que no se puede listar, o un archivo que no se puede leer, se cuenta («n no se pudieron leer») y la
    búsqueda sigue;
  - cancelar termina sin excepción.

### 4. La ventana

- **Alt+F7** (⌥F7 en macOS) abre una sola ventana, que no es modal. Hasta que se cierra, el panel se puede seguir usando.
- También la abren el botón **Buscar** de la barra de herramientas (en el primer grupo, tras Conexiones; `"search"` en
  `settings.json`, y aparece solo en una lista guardada antes de que existiera, como Renombrar en ADR 0053) y la tecla
  **Alt+F7 Buscar** de la barra de teclas de abajo, entre F8 y F10. Con los quince botones y sus etiquetas, la barra
  necesita más de 1 600 px de ancho (a 1 800 caben todas); más angosta, las etiquetas se quitan desde la última (ADR 0044).
- **Los resultados llegan en lotes, cada 100 ms,** a una lista virtualizada (`AvaloniaList.AddRange`). Nunca hay una
  actualización de la interfaz por cada archivo encontrado.
- La línea de estado muestra encontrados, carpetas revisadas y no leídas, con plurales CLDR, y la carpeta que se está
  leyendo. Al terminar dice cuánto tardó.
- **Teclas:**
  - Intro empieza o detiene la búsqueda; al terminar, el teclado pasa al primer resultado;
  - en los resultados, Intro o doble clic hace «Ir al archivo»: el panel activo va a su carpeta con el cursor encima
    y la ventana se cierra;
  - F3 abre el visor;
  - Esc detiene la búsqueda y, si no hay una en curso, cierra la ventana.
- «Nueva búsqueda» limpia los resultados y conserva lo escrito.

## Rendimiento

Lo mide `dotnet run -c Release --project tests/Tekium.Commander.Benchmarks -- --only Search`, contra las
herramientas del sistema sobre el mismo árbol:

- El árbol se genera una vez en el temporal: 200 000 archivos de ~1 KB en 4 200 carpetas. Uno de cada 97 contiene el
  texto buscado.
- Cada ronda se valida: el motor debe dar la misma cantidad de resultados que la herramienta.
- Hay 7 rondas que alternan quién va primero, y se usa la mediana.

**Resultados en macOS (Apple Silicon, 14 núcleos), árbol en caché:**

| Búsqueda | Motor | Herramienta | Ventaja del motor |
|---|---|---|---|
| Por nombre (`*.log`, 20 000 resultados) | 87 ms | `find -name`: 322 ms | **3,7×** |
| Por texto (2 062 resultados) | 1,74 s | `grep -rlF`: 5,43 s | **3,1×** |

- **Presupuestos:** al menos 2× contra `find` y 2× contra `grep`.
  - Un solo hilo da 1,1× contra `find`, así que el presupuesto falla si se pierde el paralelismo.
  - Solo se verifican en macOS, donde se midieron. En Linux, `find` y `grep` de GNU son otra referencia: se informan sin
    presupuesto hasta medirlos.
- **Recién generado** (la primera ronda tras crear los 200 000 archivos): motor 98 ms, `find` 333 ms. Pasa el
  presupuesto.
  - Antes de limitar el ancho a 8 hilos, con 14 hilos y la lectura de solo nombres, ese estado dio 683 ms contra 488 ms.
    De ahí salió el límite.
- **Primera visita** (sin vnodes vivos, tras `find /System /Library /usr /Applications -xdev`), sin presupuesto:
  - nombres: motor 566–619 ms; `find`, también en frío, 1,85 s;
  - texto: motor 2,9–4,1 s, `grep` ~23 s.
- **Árbol real, `--root /usr`** (con enlaces): los mismos 2 491 resultados que `find`, en 275 ms contra 782 ms
  (**2,8×**).

## Los resultados en una pestaña

El *Feed to listbox* de Total Commander se hizo después, como botón **Abrir en pestaña**: ver ADR 0060.

## Lo que no hace (todavía)

- **Buscar dentro de archivos comprimidos** sin entrar en ellos. Se puede buscar dentro de uno escribiendo su ruta en
  «Buscar en», porque es un sistema de archivos más.
- **Filtros por fecha, tamaño o atributos** (pestaña *Advanced* de Total Commander).
- **Hex, Office XML y plugins de contenido.**
- **Guardar búsquedas** (*Load/Save*).
- **Índice:** sigue en M7, y se elegirá midiendo contra SQLite FTS5.

## Consecuencias

- **Core:** `NameMatcher` y `ContentMatcher`, con `ContentScanner` y `ScanLane`, más sus unions de resultado.
  Pruebas: 23 de texto (cortes en cualquier byte, un carácter multibyte partido, palabras, UTF-16, Latin-1,
  expresiones regulares, una línea de 200 000 caracteres) y 14 de nombres.
- **Operations:** `FileSearch`, `SearchQuery`, `SearchProgress` e `ISearchSink`. Pruebas:
  - 11 sobre el sistema de archivos en memoria (profundidad, enlaces, carpetas y archivos ilegibles, cancelar, 81
    carpetas en paralelo);
  - 1 sobre el disco real: un enlace al padre se encuentra por nombre, pero no se entra.
- **App:** `SearchWindow` y `SearchViewModel`. Al cerrarse, la ventana suelta el catálogo de textos (`Detach`), para que
  no quede viva con sus resultados. Pruebas: 3 con la ventana real (Alt+F7, nombres e Ir al archivo, texto y
  patrón no válido, Esc y una sola ventana), con captura.
- **Catálogo:** 32 claves `search.*`, en `en` y `es`. Las cantidades van con plurales CLDR.
- **Benchmark:** `Search`, a pedido (`--only Search`; `--root <carpeta>` mide solo nombres en un árbol real, sin
  presupuesto; `--width N` fija los hilos para estudiar el ancho).
