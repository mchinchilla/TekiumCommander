# 0050 — Marcar por patrón (+ y −), invertir (*) y marcar todo (Ctrl/⌘+A)

**Estado:** aceptada · 2026-12-05 · M6

## Contexto

El marcado de a una (Insert, Espacio, Shift+flechas) existe desde M3 (ADR 0014). Faltaba marcar un grupo por nombre,
como el «Seleccionar grupo» de Total Commander: **+** abre un cuadro, se escribe `*.jpg` y quedan marcadas todas las
fotos. El usuario lo pidió, y después también invertir y marcar todo.

## Decisión

- **+ marca y − desmarca** las entradas que coinciden con un patrón, en el panel activo. Las dos abren el mismo
  diálogo (`OperationDialogs.MarkPattern`), con distinto título: «Seleccionar» y «Deseleccionar», el mismo verbo que
  la barra de estado («2 seleccionados»).
- **Se escucha el carácter, no la tecla** (`TextInput`, como la búsqueda al teclear, ADR 0026). Así funciona igual en
  cualquier distribución: en un teclado español `+` es una tecla propia, en uno estadounidense es Shift+=, y en el
  teclado numérico es otra. Un Mac portátil no tiene teclado numérico.
- **Mientras hay una búsqueda al teclear, `+` y `-` son parte del nombre** (`c++`), igual que Espacio. Sin búsqueda en
  curso nunca la empiezan: un nombre que empieza por `+` o `-` no se encuentra tecleando su primer carácter.
- **Patrón:** la misma sintaxis que el filtro del panel (`NamePattern`): con `*` o `?` es un comodín, sin ellos una
  subcadena; sin distinguir mayúsculas. Además se aceptan **varios separados por `;`** (`*.jpg;*.png`), cada uno sin
  espacios alrededor. El filtro no acepta `;`: allí un nombre con `;` sigue siendo filtrable.
- **Un patrón vacío no marca nada.** En el filtro vacío es «todo»; aquí Enter sobre un cuadro vaciado no debe marcar
  la carpeta entera. Es `MarkPattern.TryParse` en `Core`, escrito test primero.
- **Solo archivos, salvo que se marque la casilla «También carpetas»**, como en Total Commander: `+` y Enter con `*`
  marca los archivos para copiarlos sin arrastrar subcarpetas enteras.
- **El diálogo ofrece el último patrón y la casilla de la sesión**, seleccionado: escribir lo reemplaza y Enter repite
  la anterior. Al principio, `*` (no `*.*`: con este comodín `*.*` deja afuera los nombres sin punto). No se guarda en
  `settings.json`.
- **`*` invierte el marcado de todo lo que se ve, carpetas incluidas**, como en Total Commander (revisado el
  2026-12-08; ver abajo). `..` nunca se marca. Mismo carácter y misma regla que `+`: con una búsqueda al teclear en
  curso es parte del nombre.
- **Ctrl+A, o ⌘+A en macOS, marca todo lo que se ve, carpetas incluidas**, como en Total Commander y el Finder. Es una
  tecla, no un carácter: dentro de un cuadro de texto sigue seleccionando el texto.
- **Rige la regla de ADR 0014: solo lo que se ve.** Se recorre la vista, así que lo que oculta el filtro o el
  interruptor de ocultos no se marca, y `..` nunca.

### Color de las marcas

- **Las filas marcadas y el conteo «N seleccionados» son rojos**, como en Total Commander, a pedido del usuario. Antes
  eran del morado de destino (ADR 0027).
- El tono es `TcMark`, `#FF8585`: el rojo más saturado que mantiene 4,5:1 (AA) sobre el tinte cian del cursor, donde
  una fila marcada es más difícil de leer. Contraste: 7,3:1 sobre el panel, 4,6:1 sobre el cursor activo y 5,8:1
  sobre el inactivo. Un rojo puro como `#EF4444` queda en 2,8:1 sobre el cursor.
- Sigue en seminegrita: la marca no depende solo del color.

## Rendimiento

Una pasada sobre la vista con `SortedView.NameAt` (span, sin cadena por fila) y la búsqueda alternativa del
`HashSet`: solo se crea una cadena por nombre **recién** marcado, el mismo costo que marcarlo con Espacio. Las filas
ya dibujadas se actualizan con `FileRowCollection.RefreshRealizedMarks`; las demás leen el conjunto al crearse.

## Consecuencias

- `IOperationPrompts` gana `AskMarkPatternAsync`; las pruebas lo guionan como el resto.
- Marcar todo cuesta una cadena por entrada no marcada aún: el mismo costo que marcarlas de a una.

## Revisión · 2026-12-08

La primera versión invertía solo los archivos y dejaba las carpetas como estaban, porque se creyó que así lo hacía
Total Commander. El usuario lo usa a diario y lo corrigió: allí `*` invierte también las carpetas. Ahora `*` invierte
todo lo que se ve.
