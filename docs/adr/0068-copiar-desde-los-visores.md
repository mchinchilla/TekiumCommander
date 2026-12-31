# 0068 — Seleccionar y copiar desde los visores

**Estado:** aceptada · 2026-12-30 · M6

## Contexto

Los visores muestran y buscan (ADR 0061), pero casi no dejaban llevarse nada: solo Excel copiaba una celda, y Word y
Markdown un trozo de un párrafo. El usuario pidió seleccionar texto u otros objetos y copiarlos al portapapeles. Se hace
por etapas. La primera: **texto, rango de Excel e imagen completa**. La segunda: **el texto de un PDF** (§5).
La tercera: **Word y Markdown** (§6), que comparten visor. La cuarta: **las diferencias** (§7).
La quinta y última: **PowerPoint** (§8).

## Decisión

### 1. Lo común

- Ctrl+C (⌘C) copia y Ctrl+A (⌘A) selecciona todo. Un clic derecho abre el mismo menú en los visores que copian
  (`ViewerMenu`): «Copiar» y, donde aplica, «Seleccionar todo».
- Con el teclado en el cuadro de búsqueda, esas teclas son del cuadro, como las demás (ADR 0061 §3).
- **Sin nada que copiar, el portapapeles queda como estaba.**
- **Tope: 32 Mi caracteres (64 MB en memoria).** Si la selección lo pasa, no se copia nada y el visor lo dice. Un trozo
  que parece el total es peor que nada.
- Después de copiar se llama a `FlushAsync`: en Windows, sin eso, lo copiado se pierde al cerrar la app.
- El contrato de plugins no cambia.

### 2. Texto

- Arrastrar selecciona; doble clic toma la palabra, triple la línea, y Mayús+clic extiende. Arrastrar más allá de un
  borde desplaza la vista.
- **Se copia lo que dice el archivo, no lo que se dibuja.** El visor guarda líneas cortadas a 4096 caracteres y con las
  tabulaciones convertidas en espacios. La selección son solo dos posiciones (línea y columna mostrada); al copiar,
  `TextDocumentCopier` (en `Core`) vuelve a leer las líneas por `ReadLinesAsync`, con sus tabulaciones.
- El final de lo que se muestra de una línea es el final de la línea: una línea cortada se copia entera.
- «Seleccionar todo» llega al final del archivo aunque todavía se esté contando sus líneas.
- La vista pinta un fondo transparente: Avalonia solo entrega el puntero donde hay algo dibujado, y sin él un arrastre que
  empezara tras el final de una línea o en una vacía no seleccionaba nada. Lo descubrió el CI, en Linux y Windows.
- La posición del puntero se mide sobre la línea dibujada, no contando caracteres: sirve para CJK y combinantes.
- Las líneas se unen con el salto del sistema. El contrato no dice cuál tenía cada una.
- La copia lee fuera del hilo de la interfaz. Si tarda más de 300 ms, el visor lo dice. Una copia nueva cancela la
  anterior, y cerrar el visor la cancela y la espera.

### 3. Excel

- Mayús+flechas, Mayús+Re Pág/Av Pág, Mayús+Inicio, Mayús+clic, arrastrar o Ctrl+A seleccionan un rango. La celda
  seleccionada queda quieta y de ella sigue la búsqueda; el pie muestra `A1:D20`.
- Un rango toma enteros los combinados que toca.
- Ctrl+A deja la primera celda como la seleccionada y no desplaza la vista.
- Se copia **como se ve**, separado por tabuladores (`TabbedText`, en `Core`). Una celda con tabulador, salto o comillas
  va entre comillas, o se derramaría en las vecinas al pegar.
- Las filas y columnas ocultas no se copian. Un rango combinado da el valor de su primera celda y las demás en blanco. Un número que no cabe y se dibuja `###` se copia con su valor.
- Una sola celda se copia tal cual, sin comillas, como antes.

### 4. Imagen

- Se copia la imagen completa y derecha (con su orientación EXIF), a cualquier zoom.
- Es un mapa de bits propio: el visor libera el suyo al cerrar, y el portapapeles puede pedir los píxeles después.

### 5. PDF

- El ratón y las teclas hacen lo mismo que en el visor de texto (§2), sobre las páginas dibujadas. El texto y la caja de
  cada carácter salen de `IPageText` (ADR 0061): un plugin que no lo implementa sigue sin selección ni menú.
- `PageTextMap` (en `Core`) arma las líneas de una página una sola vez y lleva un punto a un lugar del texto: primero la
  línea más cercana, luego el carácter. Los renglones se marcan enteros de alto, no letra por letra.
- **El texto nunca se lee en el hilo de la interfaz**: PDFium atiende de a uno y puede estar dibujando una página. Se pide
  al pasar el puntero, y se guarda el de 12 páginas como máximo. Un clic o un arrastre sobre una página sin leer queda
  anotado, en puntos de la página, y se resuelve cuando llega su texto, aunque ya se haya soltado el botón.
- El espacio entre dos páginas es el final de la de arriba.
- Se copia en el orden en que el documento guarda el texto, leyendo página por página sin guardar ninguna. Una página que
  no se puede leer detiene la copia y el visor lo dice: un hueco no se notaría.
- El guion que parte una palabra al final de un renglón se copia como guion; PDFium lo da como U+0002.
- Si solo hay saltos de línea, como en un PDF escaneado, no se copia nada.
- La selección se marca en violeta: el blanco translúcido de los otros visores no se ve sobre papel, y el celeste es el de
  lo encontrado.

### 6. Word y Markdown

- La selección cruza párrafos, listas y tablas, con el ratón y las teclas del §2; el triple clic toma el párrafo. Antes
  cada párrafo era un `SelectableTextBlock` con su selección propia. Ahora la ventana sigue el ratón y cada párrafo
  (`DocumentTextBlock`) dibuja solo su parte, así que la selección sigue ahí aunque su fila salga de la vista.
- Un lugar es fila de la vista, párrafo y carácter (`DocumentPlace`, en `Core`). Un punto se busca por estructura: la
  fila, la celda y el párrafo más cercanos. En la parte vacía de una celda sigue siendo esa celda.
- Un salto de línea dentro de un párrafo queda en su texto. Como `LineBreak` ocupa dos caracteres en Windows, y los
  lugares dejarían de coincidir.
- Al copiar (`DocumentTextCopier`, en `Core`), un párrafo es una línea y las imágenes no dejan nada:
  - una lista lleva su número o su viñeta, salvo que se copie solo un trozo de un elemento;
  - una tabla va separada por tabuladores, como un rango de Excel (§3). Si empieza a mitad de una fila y sigue en otras,
    las celdas anteriores van en blanco para que las columnas no se corran;
  - dentro de una sola celda es texto normal, sin comillas. Una tabla de una sola columna también: así llegan los bloques
    de código y las citas.

### 7. Diferencias

- Se selecciona un lado a la vez, con el ratón y las teclas del §2. Seleccionar en un lado borra lo del otro, y un
  arrastre se queda en el lado donde empezó aunque el puntero pase a la otra columna.
- Cada lado ya era un visor de texto por dentro (ADR 0064 §3): se copia lo que dice su archivo, con sus tabulaciones y sin
  las filas vacías que solo enfrentan al otro lado. Una de esas filas cuenta como el final de la línea de arriba;
  un doble o triple clic en ella no selecciona nada.
- Copiar un lado detiene la copia del otro que siga en curso: al terminar después, reemplazaría a la más nueva.
- Ctrl+A (⌘A) selecciona todo el lado del último clic, también el del botón derecho; antes de un clic, el izquierdo.

### 8. PowerPoint

- El texto de las diapositivas se selecciona con el ratón y las teclas del §2, de un cuadro a otro, por las tablas y de
  una diapositiva a la siguiente; el triple clic toma el párrafo. Un texto girado se toma donde se dibuja.
- `SlideTexts` (en `Core`) pasa cada cuadro y cada tabla con texto a una fila como las de un documento, en el orden del
  archivo. Los lugares, la selección y la copia son entonces los de Word (§6): viñetas, tabuladores y celdas combinadas
  incluidos. Un cuadro sin texto no cuenta. Entre cuadros y entre diapositivas va un solo salto de línea.
- `SlideDrawing` anota dónde dibujó cada texto, con su giro. Un punto busca el cuadro más cercano; si varios se solapan, el
  texto más cercano, y al final el de encima. Entre dos diapositivas, y en una sin texto, es el final del texto anterior.
- Quien dibuja es `FormattedText`, que no dice qué carácter hay en un punto; para medir se usa un `TextLayout` igual. Las
  marcas de la búsqueda (ADR 0061) pasan también por él: con `FormattedText`, en un texto de derecha a izquierda salían en
  espejo, sobre otra palabra.
- Ctrl+A (⌘A) selecciona el texto de todas las diapositivas, ocultas incluidas, **sin las notas**. Las notas conservan su
  propia selección: con el teclado en ellas, las teclas son suyas.

## Verificación

- En `Core`: `TextDocumentCopierTests`, `TextWordsTests` y `TabbedTextTests`, escritas antes que el código.
- Con las ventanas reales en Avalonia headless, ratón y teclado: `TextCopyTests`, `SheetCopyTests` y, en
  `ImageViewerWindowTests`, copiar una foto girada, cerrar el visor y leer la imagen del portapapeles. Capturas
  `viewer-text-selection` y `viewer-xlsx-range`.
- Con el plugin de texto real, un archivo CRLF con tabulaciones (`ViewerWindowTests`).
- Preparar la copia de una imagen de 48 megapíxeles ocupa el hilo de la interfaz 18 ms (52 la primera vez), en Release y
  headless en Apple Silicon. Lo que tarde después el portapapeles del sistema no se midió.
- PDF: `PageTextMapTests` y `PageTextCopierTests` en `Core`; `PageCopyTests` con la ventana, el plugin y PDFium reales
  (de una página a otra, desde el margen y entre páginas, antes de que se lea el texto, y un PDF sin texto). Captura
  `viewer-pdf-selection`.
- Word y Markdown: `DocumentTextCopierTests` en `Core`; `RichTextCopyTests` con la ventana y el plugin de Markdown reales
  (listas, tablas, texto de derecha a izquierda, arrastrar desde el margen y más allá del borde) y un `.docx` copiado
  entero (`RichTextViewerWindowTests`). Captura `viewer-rich-selection`.
- Diferencias: `DiffRowsTests` en `Core` y `DiffCopyTests` con la ventana real (también con desplazamiento lateral, los
  clics en filas vacías y dos copias a la vez). Captura `viewer-diff-selection`.
- PowerPoint: `SlideTextsTests` en `Core`; `SlideCopyTests` con la ventana real (texto girado, tablas, zoom y
  desplazamiento, varias diapositivas, notas) y el plugin real en `SlideViewerWindowTests`. `SlideTextLayoutTests` pinta un
  carácter de rojo y comprueba, por los píxeles, que se encuentra y se marca donde se dibuja, en cada alineación y también
  de derecha a izquierda. Con seis presentaciones reales (76 diapositivas) se copió cada párrafo dibujado, y marcar todo el
  texto de la diapositiva más cargada tarda 0,13 ms en Apple Silicon. Capturas `viewer-pptx-selection` y `viewer-pptx-selection-dark`.
- **Sin verificar:** el portapapeles real de macOS, Windows y Linux, sobre todo con imágenes. El de las pruebas es el de
  Avalonia headless, en memoria. Tampoco se midió el tiempo de copiar una selección grande.

## Límites conocidos

- El visor de texto no tiene cursor: con el teclado solo se selecciona todo.
- El último salto de línea del archivo no se copia: el contrato no dice si lo hay.
- Tras un doble clic, arrastrar no extiende por palabras.
- En Excel, un clic en un encabezado no selecciona la fila o la columna.
- Una imagen de más de 50 megapíxeles se copia reducida, como se decodifica (ADR 0036).
- Se copia texto plano, sin formato.
- Si el sistema rechaza la copia (el portapapeles ocupado por otra app, en Windows), el visor no lo dice.

- En un PDF, el orden de lo copiado es el del documento: en columnas o tablas puede no ser el que se ve. Un texto vertical
  se marca carácter por carácter.
- Un PDF escaneado deja seleccionar todo, pero no copia nada ni explica por qué.
- En una presentación, el orden de lo copiado es el del archivo, que es el de pintado: puede no ser el de lectura. Lo que
  un gráfico o un objeto incrustado dice no se selecciona: solo se dibuja su recuadro.
