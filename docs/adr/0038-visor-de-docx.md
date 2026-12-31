# 0038 — Visor de documentos de Word

**Estado:** aceptada · 2026-12-03

## Contexto

Cuarto visor, con el planteamiento de los ADR 0035 a 0037: el plugin reconoce el archivo y entrega un modelo; la app
lo dibuja.

Con el PDF, el plugin traía el motor (PDFium) y entregaba páginas dibujadas. Con un `.docx` no hay un equivalente:

- **Dibujarlo como lo pagina Word** exige un motor de maquetación de procesador de textos. El único completo y libre
  es LibreOffice: cientos de MB, un proceso aparte, segundos para abrir. No cabe en un plugin de un gestor de archivos.
- **Un `.docx` es un ZIP de XML.** La BCL lee las dos cosas sin dependencias: `ZipArchive` y `XmlReader`. No se
  evaluó ninguna biblioteca (Open XML SDK u otras): la BCL alcanzó, y lo que hace falta de Word para verlo (no para
  editarlo) cabe en unas 2500 líneas.

## Decisión

### 1. El plugin lee el paquete y entrega texto con formato; la app lo refluye

El plugin lee el documento y entrega un `RichDocument`: párrafos, tablas e imágenes, con el formato ya resuelto. La
app lo dibuja ajustado al ancho de la ventana, no en páginas. Lo que se ve es el contenido y su formato, no la
maquetación de Word.

- **Sin dependencias:** el plugin publicado pesa 100 KB.
- **El modelo son datos planos:** tipos del contrato, cadenas y arreglos. No es `IAsyncDisposable` ni guarda nada del
  plugin. Al terminar de abrir, el documento es de la app (como una imagen ya decodificada, ADR 0036 §5). Descargar
  el plugin de Word, o el del `.zip` donde estaba el documento, no cierra la ventana; el contexto se recolecta igual.
  Las pruebas lo verifican en los dos casos.

### 2. Contrato 0.11

```csharp
public readonly record struct RichTextView(RichDocument Document);
public sealed record RichDocument(string FormatName, long Length, IReadOnlyList<DocumentBlock> Blocks);
public union DocumentBlock(DocumentParagraph, DocumentTable, DocumentImage);

public sealed record DocumentParagraph(IReadOnlyList<DocumentRun> Runs, ParagraphAlignment Alignment)
{   // HeadingLevel (1–6), ListMarker ("2.", "b)", "•"), ListLevel, RightToLeft, SpaceBefore, SpaceAfter
}
public readonly record struct DocumentRun(string Text, RunStyle Style, double Size, uint? Color) { string? Link; }
public enum RunStyle { Bold, Italic, Underline, Strikethrough, Superscript, Subscript, Monospace }   // [Flags]
public enum ParagraphAlignment { Start, Center, End, Justify }   // lógica, no izquierda/derecha
public sealed record DocumentTable(IReadOnlyList<double> ColumnWidths, IReadOnlyList<DocumentTableRow> Rows) { bool Borders; }
public sealed record DocumentImage(ImageEncoding? Encoding, ReadOnlyMemory<byte> Content, double Width, double Height)
{   // PixelWidth, PixelHeight: de la cabecera, para rechazar una imagen enorme antes de decodificarla
}
```

- **Genérico, no de Word.** Un visor de ODT, RTF o EPUB entregaría lo mismo.
- **Tamaños en puntos.** Un `null` (o 0 en `Size`) significa que el documento no lo dice, y la app elige.
- **Las imágenes van codificadas, tal como están en el paquete.** La app las decodifica al mostrarlas, con el mismo
  códec que el visor de imágenes. `Encoding` en null quiere decir que la app no sabe decodificarla (EMF, WMF, TIFF): se
  muestra un recuadro con el aviso.
- `OpenViewResult` gana el caso `RichTextView`.

### 3. Leer el paquete

- **Reconocerlo:**
  - ZIP con una parte bajo `word/` entre las cabeceras locales de los primeros 8 KiB: firma, confianza 90. Se
    recorren las cabeceras; no basta con buscar el texto.
  - ZIP con nombre `.docx`, `.docm`, `.dotx` o `.dotm`: confianza 60.
  - Archivo compuesto OLE con uno de esos nombres: confianza 60 (así cifra Word sus documentos).
  - Un `.xlsx` o `.pptx` no se reconoce: sus partes van bajo `xl/` y `ppt/`.
- **La parte principal** se busca por la relación `officeDocument` de `_rels/.rels`, no por la ruta
  `word/document.xml`, y se confirma por su tipo de contenido en `[Content_Types].xml`. Una hoja de cálculo con la
  extensión cambiada responde `Unsupported`.
- **Cifrado:** un archivo compuesto con el flujo `EncryptedPackage` responde `Unreadable(Encrypted)`. Uno sin él es
  un `.doc` antiguo con otro nombre: `Unsupported`.
- **Límites:**
  - el archivo entero en memoria, hasta 256 MiB (un ZIP pide acceso aleatorio);
  - cada parte XML hasta 256 MiB descomprimida, cortada por un flujo con tope aunque la entrada declare menos;
  - una imagen hasta 32 MiB, y 128 MiB entre todas; las demás se muestran como recuadro;
  - tablas anidadas hasta 8 niveles;
  - elementos anidados hasta 256 niveles: controles de contenido, revisiones y vínculos pueden anidarse sin fin, y
    cada nivel es una llamada. Un desbordamiento de pila no se puede atrapar y cierra la app; lo que pasa del tope se
    salta con `XmlReader.Skip`, que no recurre. Una prueba con 50 000 niveles lo verifica (sin el tope, la prueba
    tumba el proceso);
  - un millón de bloques: más que eso responde `Unsupported`. Una parte de 256 MiB de párrafos vacíos serían decenas
    de millones.
- **`XmlReader` sin DTD** (`DtdProcessing.Prohibit`), sin resolver y con tope de caracteres. Un XML mal formado, con
  DTD o cortado da `Unreadable(Damaged)`.
- **Excepciones de frontera:** `ZipArchive` solo sabe decir "ZIP dañado" con `InvalidDataException`, y `XmlReader`
  "XML dañado" con `XmlException`. Se atrapan solo esas dos, en un solo punto (`DocxFileViewer.Parse`), y se
  convierten en `Unreadable(Damaged)`. Es la misma frontera que el lector de ZIP del ADR 0017.

**Estilos** (`styles.xml`):

- El formato se resuelve por niveles, cada uno sobre el anterior: valores por defecto del documento, estilo de
  párrafo (con su cadena `basedOn`), estilo de carácter, y el formato propio del trozo.
- **Un encabezado** se reconoce por su nivel de esquema (`outlineLvl`) o por el nombre interno del estilo
  ("heading 1", "Title"). El id no sirve: Word lo traduce (en español, `Ttulo1`).
- **Una tabla tiene bordes** si su `tblBorders` o el de su estilo traza alguna línea que no sea `nil` ni `none`.

**Listas** (`numbering.xml`):

- Se cuentan en el orden del documento.
- Formatos soportados:
  - números decimales, con o sin cero delante;
  - letras minúsculas y mayúsculas;
  - romanos en minúscula y mayúscula;
  - viñetas.
- Cualquier otro formato se escribe como número decimal.
- Las listas que comparten definición siguen la cuenta entre sí, como en Word. Una con `startOverride` reinicia la
  suya.
- Las viñetas de Symbol y Wingdings están en el área de uso privado. Las comunes se traducen (`•`, `▪`, `➢`, `✓`) y
  el resto queda como `•`.

**Lo que da texto equivocado si se lee mal**, cubierto por pruebas:

- **Revisiones:** se descarta lo borrado (`w:del`, `w:moveFrom`) y se lee lo insertado (`w:ins`, `w:moveTo`).
- **Contenedores:** se lee dentro de controles de contenido (`w:sdt`), etiquetas inteligentes, vínculos y campos
  simples.
- **`mc:AlternateContent`:** solo la primera opción. Si no, un cuadro de texto aparece dos veces (Word lo escribe en
  DrawingML y otra vez en VML). `textutil` de macOS sí lo duplica.
- **Campos:** se muestra el resultado, nunca la instrucción (`PAGE \* MERGEFORMAT`), también en campos anidados.
- **Texto oculto** (`w:vanish`): no se muestra.
- **Ecuaciones:** su texto en orden, en cursiva, sin la maquetación.
- **Saltos:** un salto de línea parte la línea. Un salto de página o de columna no significa nada en una vista
  refluida.
- **OOXML estricto** (ISO 29500): sus espacios de nombres se aceptan igual que los de transición.

### 4. La ventana

- **El documento va sobre una hoja blanca**, de 816 DIP de ancho al 100 % (8,5 pulgadas), con márgenes iguales a
  los dos lados. El texto se refluye dentro de la hoja, o dentro de la ventana si es más angosta. No hay
  desplazamiento horizontal.
- **Cada bloque es una fila de una lista virtualizada:** solo se construye lo visible. Una tabla larga se parte en
  tramos de 20 filas, con las mismas columnas.
- **Párrafos:**
  - un `SelectableTextBlock` de trozos con su formato y color;
  - un vínculo sin color propio se ve azul y subrayado;
  - la tipografía es la de la app; un trozo en Courier, Consolas, Menlo, Cascadia o una "… Mono" usa la
    monoespaciada de la app;
  - las viñetas, la sangría y el hueco son columnas, no márgenes, así giran con la dirección;
  - cada párrafo lleva su propia dirección: uno en árabe o hebreo empieza a la derecha, cualquiera sea el idioma de
    la interfaz;
  - el espaciado es el del documento (`w:spacing`, con el espaciado contextual de las listas); donde no lo dice,
    6 pt después y 10 pt antes de un encabezado.
- **Imágenes:**
  - al tamaño que da el documento, o más angostas con las mismas proporciones, al inicio de la línea;
  - reservan su lugar antes de decodificarse, así nada salta cuando llegan;
  - se decodifican en el pool al entrar en vista, a dos veces su ancho al 100 %, de a una;
  - con los límites del visor de imágenes (ADR 0036 §4): el plugin lee el tamaño en píxeles de la cabecera (PNG,
    JPEG, GIF, BMP, WebP), y una que pase de 100 millones de píxeles se muestra como recuadro sin decodificarse. Un
    PNG se decodifica entero antes de reducirse, así que un archivo chico podría pedir gigas;
  - se guardan hasta 48 millones de píxeles (unos 190 MB). Una imagen en pantalla nunca se suelta; las que salieron
    de la vista se sueltan, primero las más viejas.
- **Teclas:**
  - flechas, RePág/AvPág, Espacio, Inicio y Fin: desplazarse;
  - `+` y `−`: zoom, de 50 % a 300 %;
  - `0` o `1`: 100 %;
  - Esc, F3 o F10: cerrar.
- **Selección:** se puede seleccionar texto dentro de un párrafo, no entre párrafos. Desde el ADR 0068 §6, en todo el
  documento.
- **Pie:** el formato ("DOCX"), el tamaño del archivo y el zoom.

## Verificación con archivos reales

Se leyeron los 33 `.docx` distintos que Spotlight encuentra en este Mac fuera de OneDrive:

- **Abiertos:** 32. El restante es un ZIP sin directorio central, y responde `Damaged`. Los archivos de OneDrive que no
  estaban descargados no se tocaron.
- **Texto:** se comparó palabra por palabra contra `textutil -convert txt`, con el lector final. Coincide exacto en
  31. En el restante, las diferencias son de `textutil`:
  - repite el texto de cada cuadro de texto (su versión DrawingML y su versión VML);
  - pierde el texto que sigue a un cuadro de texto en el mismo párrafo (", CEO" en "Preparada por: …, CEO").
- **Tiempo:** el documento más largo (1527 bloques, 92 tablas, 76 imágenes, 13 MB) se lee en unos 55 ms.
- **Comparación visual:** dos documentos se compararon con su miniatura de Quick Look. Coinciden títulos, colores,
  alineación, viñetas, diagramas y vínculos. La tipografía es la de la app.

## Consecuencias

- **Contrato 0.11.** `OpenViewResult` gana un caso: los plugins se recompilan.
- **Plugin nuevo:** `plugins/Tekium.Commander.Plugin.DocxViewer` (`tekium.viewer.docx`, carpeta `docx-viewer`).
- **No se ve:**
  - la paginación;
  - encabezados y pies de página, notas al pie y al final, comentarios;
  - cuadros de texto y figuras flotantes en su posición (van después de su párrafo);
  - gráficos de Office y objetos OLE;
  - sombreados, interlineado, tabulaciones con relleno, columnas;
  - las fuentes del documento: se usan las de la app.
- **No se abre:** el `.doc` binario anterior a 2007, ni un documento con contraseña. Todavía no hay forma de
  escribirla.
- **Pendiente:**
  - buscar texto;
  - seleccionar entre párrafos (hecho: ADR 0068 §6);
  - notas al pie;
  - ODT y RTF, con el mismo modelo.
