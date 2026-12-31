# 0068 — Seleccionar y copiar desde los visores

**Estado:** aceptada · 2026-12-30 · M6

## Contexto

Los visores muestran y buscan (ADR 0061), pero casi no dejaban llevarse nada: solo Excel copiaba una celda, y Word y
Markdown un trozo de un párrafo. El usuario pidió seleccionar texto u otros objetos y copiarlos al portapapeles. Se hace
por etapas; esta es la primera: **texto, rango de Excel e imagen completa**.

## Decisión

### 1. Lo común

- Ctrl+C (⌘C) copia y Ctrl+A (⌘A) selecciona todo. Un clic derecho abre el mismo menú en los tres visores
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

## Verificación

- En `Core`: `TextDocumentCopierTests`, `TextWordsTests` y `TabbedTextTests`, escritas antes que el código.
- Con las ventanas reales en Avalonia headless, ratón y teclado: `TextCopyTests`, `SheetCopyTests` y, en
  `ImageViewerWindowTests`, copiar una foto girada, cerrar el visor y leer la imagen del portapapeles. Capturas
  `viewer-text-selection` y `viewer-xlsx-range`.
- Con el plugin de texto real, un archivo CRLF con tabulaciones (`ViewerWindowTests`).
- Preparar la copia de una imagen de 48 megapíxeles ocupa el hilo de la interfaz 18 ms (52 la primera vez), en Release y
  headless en Apple Silicon. Lo que tarde después el portapapeles del sistema no se midió.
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

## Pendiente

1. PDF: seleccionar sobre la página con las cajas de `IPageText` (ADR 0061 §8).
2. Word y Markdown, seleccionando a través de párrafos y tablas; el visor de diferencias, un lado a la vez; PowerPoint.
