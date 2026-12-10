# 0061 — Búsqueda dentro de los visores

**Estado:** aceptada · 2026-12-10 · M6

## Contexto

Ningún visor buscaba. El ADR 0035 lo dejó anotado como pendiente desde el primer visor. El usuario lo pidió para todos
los visores donde aplica: texto, Markdown y Word, Excel y PowerPoint. Las imágenes no tienen texto. El PDF queda para
el final, porque su visor dibuja páginas como imagen.

Tres hechos del código deciden el diseño:

- **El visor de texto nunca tiene el archivo en memoria.** Lee bloques de 128 líneas a pedido y guarda 64 bloques
  (ADR 0035 §5). El documento atiende una llamada a la vez.
- **`ContentMatcher` (ADR 0059) solo responde sí o no.** Es el motor de «buscar texto» de Alt+F7. Un visor necesita
  además *dónde* está cada coincidencia.
- **F3 cierra el visor**, igual que Esc y F10. En el Lister de Total Commander, F3 es «buscar siguiente».

## Decisión

### 1. Un solo motor: el de Alt+F7, que ahora también dice dónde

- `ContentMatcher` gana `TryFindNext(texto, desde)` y `TryFindPrevious(texto, antes de)`. Devuelven un `TextMatch`
  (inicio y largo) dentro de un texto completo: una línea, un párrafo, una celda.
- Las reglas son las mismas: mayúsculas, palabra completa y expresión regular sin retroceso. Una prueba verifica que
  lo que Alt+F7 encuentra en un archivo, el visor lo encuentra en la línea, y al revés.
- **«Anterior» recorre hacia adelante y se queda con la última.** Las expresiones sin retroceso no corren de derecha a
  izquierda. Recorre coincidencias que no se solapan, las mismas en las que se detiene «siguiente».
- **Una coincidencia vacía no cuenta** (`a*` donde no hay ninguna `a`). Así «siguiente» siempre avanza.

### 2. Una sola barra para todos los visores

- `FindBar` (vista) y `FindBarViewModel` son comunes. La barra guarda el texto, las tres opciones y lo que dijo la
  última búsqueda. No busca: pide, y cada visor busca sobre su propio tipo de documento.
- Las opciones usan las mismas palabras del catálogo que Alt+F7. «Palabra completa» se desactiva con expresión regular.
- Cambiar el texto o una opción olvida la coincidencia mostrada y detiene la búsqueda en curso.
- **Se busca al pedirlo, no al teclear.** En un archivo de varios GB, cada tecla lanzaría un recorrido del archivo.

### 3. Teclas

| Tecla | Efecto |
|---|---|
| F7, Ctrl+F (⌘F en macOS) | Abre la barra con el foco en el cuadro y el texto anterior seleccionado |
| Intro, Mayús+Intro | Siguiente y anterior, con el foco en la barra |
| F3, Mayús+F3 | Siguiente y anterior **mientras la barra está abierta**; sin barra, F3 sigue cerrando el visor |
| Esc | Detiene la búsqueda en curso; si no hay, cierra la barra; si no hay barra, cierra el visor |

- La ventana le pasa cada tecla primero a la barra (`FindBar.TakeKey`). La barra toma las suyas y además reclama, sin
  marcarlas como atendidas, las que se teclean en su cuadro. Sin eso, Espacio pasaría de página en vez de escribirse.
- Al cerrar la barra, el teclado vuelve al contenido y el resaltado desaparece. El texto se conserva para la próxima.

### 4. Visor de texto: busca por la misma lectura por líneas

- `TextDocumentFinder` (en `Core/Search`) recorre el documento con `ITextDocument.ReadLinesAsync`, 256 líneas por
  lectura. **El contrato de plugins no cambia.**
- Entre dos lecturas el documento atiende a la vista, así que se puede seguir desplazando mientras busca. La
  cancelación también ocurre entre lecturas.
- **Desde dónde:** desde la coincidencia mostrada si sigue en pantalla; si el usuario se desplazó, desde la primera
  línea visible.
- **Da la vuelta.** Al llegar al final sigue desde el inicio (y al revés hacia atrás) hasta donde empezó, y la barra lo
  dice. Si no hay nada, dice que no se encontró.
- **Cada línea se busca hasta 65 536 caracteres**, el mismo tope que usa Alt+F7 para una expresión regular. Si alguna
  línea era más larga y no hubo coincidencia, el mensaje lo aclara.
- **El visor muestra 4 096 caracteres por línea.** Una coincidencia más allá no se puede resaltar: el visor va a la
  línea, resalta su número y la barra lo dice.
- **La vista solo se desplaza dentro de lo que conoce.** La búsqueda puede ir por delante del índice de líneas y de los
  bloques decodificados. Al encontrar, el visor amplía el número de líneas conocidas y el ancho máximo hasta incluir
  la coincidencia; el índice en segundo plano nunca los reduce.
- **El resaltado se mide sobre la línea dibujada** (`FormattedText.BuildHighlightGeometry`), no contando caracteres.
  Las tabulaciones se convierten de posición en el archivo a columna mostrada.
- Cerrar el visor, o descargar su plugin, espera a la búsqueda en curso como a cualquier otra lectura.

### 5. Markdown y Word: el documento ya está en memoria

- La primera búsqueda encuentra **todas** las coincidencias de una vez, fuera del hilo de la interfaz, y la barra dice
  «3 de 12». Las siguientes solo avanzan por esa lista. Cambiar el texto o una opción la descarta.
- Se busca en el **texto del párrafo completo**, no en cada fragmento con formato. Así se encuentra «needle» aunque
  «nee» sea normal y «dle» cursiva. El resaltado parte los fragmentos donde empieza y termina la coincidencia.
- Las celdas de las tablas y las tablas anidadas cuentan, en el orden en que se dibujan. `DocumentItem` enumera los
  párrafos de una fila de la vista; la vista numera los que construye en el mismo orden. Una celda que no se dibuja
  (más celdas que columnas) tampoco se busca.
- La primera búsqueda empieza en la primera fila visible. Desde ahí, «siguiente» sigue desde la coincidencia actual
  aunque el usuario se haya desplazado.
- Para mostrarla, la lista se desplaza hasta la fila y después hasta el párrafo. Solo se reconstruyen las dos filas
  afectadas: la que deja la coincidencia y la que la recibe.
- Esc, Espacio, `+` y `−` tecleados en el cuadro se escriben; no cierran, ni pasan de página, ni cambian el zoom.

### 6. Excel: celda por celda, por el texto que muestra

- Cada celda que contiene el texto es una coincidencia, como en una hoja de cálculo. Se recorren todas las hojas
  visibles, por fila y columna. Las hojas, filas y columnas ocultas no se buscan, porque no se pueden mostrar.
- **Se busca el valor como se ve, no como se guarda.** `1234.5` con formato `#,##0.00` se encuentra como «1,234.50»
  (con el separador del idioma del usuario), no como «1234.5».
- La primera búsqueda empieza **después de la celda seleccionada**, como «Buscar siguiente» en una hoja de cálculo.
- Ir a una coincidencia cambia de hoja si hace falta, selecciona la celda y la lleva a la vista. La selección es el
  resaltado.
- El recorrido usa su propia caché de formatos: la de la cuadrícula se usa en el hilo de la interfaz al mismo tiempo.

### 7. PowerPoint: el texto de las láminas, sus tablas y sus notas

- Se busca en los cuadros de texto y en las celdas de las tablas de cada lámina, en el orden en que se pintan, y
  después en sus notas. Como en Word, todas las coincidencias se encuentran de una vez y la barra dice «3 de 12».
  La primera búsqueda empieza en la lámina que se está viendo.
- **La marca se dibuja sobre la lámina.** `SlideDrawing.Mark` recorre los elementos con el mismo código que dibuja la
  lámina, pero solo pinta, translúcido, el rectángulo de la coincidencia en el texto que la contiene. Así queda en su
  sitio aunque el cuadro esté girado, anclado abajo o dentro de una tabla. Se guarda la última marca, para no
  recalcularla en cada cuadro.
- Una coincidencia en las notas se selecciona en el panel de notas, con el color de la búsqueda.
- Ir a una coincidencia lleva a su lámina. Con mucho zoom, la palabra puede quedar fuera de la parte visible.

### 8. PDF: el contrato pasa a 0.18 con una interfaz opcional

- El contrato solo le pedía al documento paginado dibujar páginas como imagen. Se agrega **`IPageText`**, una interfaz
  **opcional**: `ReadTextAsync(página)` devuelve `PageText`, el texto de la página y, por cada unidad UTF-16, la caja
  (`PageTextBox`) donde se dibuja, en puntos desde la esquina superior izquierda de la página tal como la dibuja
  `RenderAsync`. El resultado es una union (`PageTextResult`: texto, ilegible, falló, cancelado).
- Es un cambio aditivo: un documento que no la implementa sigue mostrándose igual, solo que sin búsqueda (F7 no hace
  nada). Contrato 0.18 (ADR 0007).
- El plugin de PDF la implementa con las funciones de texto de PDFium (`FPDFText_*`), bajo el mismo candado que el
  dibujo. Las cajas se pasan a la página dibujada con `FPDF_PageToDevice`, así que una página girada (`/Rotate`) o
  con otro origen se marca bien. Un carácter fuera del plano básico ocupa dos unidades y lleva la misma caja en las dos.
- La primera búsqueda lee el texto de **todas** las páginas fuera del hilo de la interfaz y guarda solo las
  coincidencias con sus rectángulos, no el texto. Entre página y página se pueden dibujar otras y se puede cancelar.
  Cerrar el visor espera a que la búsqueda termine antes de cerrar el documento.
- `TextLineBoxes` (núcleo, con pruebas) une las cajas de los caracteres de una coincidencia en un rectángulo por
  línea. La vista los pinta translúcidos sobre la página y la desplaza hasta la primera línea.
- Una página escaneada no tiene texto: no se encuentra nada en ella. No hay reconocimiento de caracteres (OCR).

### 9. Desde Alt+F7

- F3 sobre un resultado de una búsqueda **por texto** abre el visor (de texto o de Markdown) con la barra ya puesta (texto y opciones de esa
  búsqueda) y en la primera coincidencia. El teclado queda en el archivo: F3 sigue a la siguiente.
- No aplica a una búsqueda solo por nombre, ni a «archivos que NO contienen el texto».

## Medición

Archivo de registro de 1,08 GB y 12 000 001 líneas, texto solo en la última línea, macOS en Apple Silicon, compilación
Release, **caché de archivos caliente** (recién escrito):

| Búsqueda | Tiempo |
|---|---|
| Hasta la última línea, recién abierto | 1,06 s |
| Lo mismo, segunda vez | 0,88 s |
| Texto que no está (recorre todo) | 0,86 s |

No se midió con la caché fría ni en un servidor remoto; ahí manda la lectura. Por esa cifra no hizo falta una interfaz
de búsqueda propia en el documento.

## Consecuencias

- Un archivo encontrado por su texto se abre ya en ese texto.
- F3 deja de cerrar el visor mientras la barra está abierta. Es el único cambio de una tecla existente.
- La barra ocupa dos renglones, para que las tres opciones quepan en una ventana angosta sin iconos con letras.

## Límites conocidos

- Solo se resalta la coincidencia actual, no todas las visibles.
- No hay conteo («3 de 12») en el visor de texto: exigiría recorrer el archivo entero en cada búsqueda.
- En Markdown y Word, un párrafo muy largo se lleva a la vista entero; la coincidencia puede quedar abajo, dentro de él.
- Alt+F7 busca en los bytes del archivo: no encuentra texto dentro de un .docx (es un zip). El visor de Word sí.
- Una coincidencia no cruza líneas.
- En una línea de más de 65 536 caracteres, lo que pasa de ahí no se busca.
- El ancho desplazable se calcula por número de caracteres (ADR 0035). En una línea larga de caracteres anchos (CJK),
  una coincidencia muy a la derecha puede quedar fuera de alcance.
- PDF: la búsqueda lee todas las páginas la primera vez; en un documento de miles de páginas tarda. No se midió.
- Imágenes: no aplica.
