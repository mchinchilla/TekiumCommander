# 0039 — Visor de hojas de cálculo

**Estado:** aceptada · 2026-12-03

## Contexto

Quinto visor, con el planteamiento de los ADR 0035 a 0038: el plugin reconoce el archivo y entrega un modelo; la app
lo dibuja.

Un `.xlsx` es, como un `.docx`, un ZIP de XML, y la BCL lo lee sin dependencias. Lo que cambia es el tamaño y la
forma:

- **El tamaño.** Un documento de Word rara vez pasa de unos miles de párrafos. Una hoja llega a 1 048 576 filas por
  16 384 columnas, y un libro real de esta máquina tiene 12,5 millones de celdas en 83 MB. El modelo tiene que ser
  compacto, y la vista no puede crear un objeto por celda.
- **Los valores no son texto.** Una celda guarda un número (`45292.5`) y un formato (`d/m/yyyy h:mm`). Lo que se ve
  depende del formato y del idioma: el mismo número es `1/1/2024 12:00` en un sistema y `1/1/2024 12:00 p. m.` en
  otro, y un formato del sistema (`[$-F800]`) significa "fecha larga del usuario".

## Decisión

### 1. El plugin lee el libro y entrega celdas sin formatear; la app las formatea al dibujarlas

El plugin entrega un `Workbook`: hojas de celdas con su valor crudo, cadenas y estilos. La app formatea solo las
celdas que dibuja, y la seleccionada, con el formateador de `Core` y en la cultura del usuario.

- **Formatear al dibujar** cuesta lo que cuesta una pantalla, no lo que cuesta el libro. Formatear 4 millones de
  celdas al abrir serían 4 millones de cadenas.
- **El formateador vive en `Core`** (`Core/Sheets/CellFormat`): es código puro y determinista, con pruebas primero
  (TDD). Un visor de ODS o CSV lo reutilizaría.
- **Sin dependencias:** el plugin publicado pesa 53 KB.
- **El modelo son datos planos:** al terminar de abrir, el libro es de la app. Descargar el plugin, o el del `.zip`
  donde estaba el libro, no cierra la ventana; el contexto se recolecta igual. Las pruebas lo verifican en los dos
  casos.

### 2. Contrato 0.12

```csharp
public readonly record struct SheetView(Workbook Workbook);
public sealed record Workbook(string FormatName, long Length, IReadOnlyList<Worksheet> Sheets,
    IReadOnlyList<string> Strings, IReadOnlyList<CellStyle> Styles) { bool Date1904; }
public sealed record Worksheet(string Name, ReadOnlyMemory<SheetCell> Cells)
{   // RowCount, ColumnCount, DefaultColumnWidth, DefaultRowHeight, Columns, Rows, Merged,
    // FrozenRows, FrozenColumns, RightToLeft, ShowGridLines, Hidden, Truncated
}
public readonly record struct SheetCell(int Row, int Column, int Style, CellKind Kind, double Value);   // 24 bytes
public enum CellKind : byte { Number, Text, Boolean, Error, Blank }
public sealed record CellStyle(string NumberFormat)
{   // Font (RunStyle), FontSize, Color, Fill, Horizontal, Vertical, Wrap, Indent, Borders
}
public enum CellAlignment { General, Start, Center, End }        // lógica, no izquierda/derecha
public enum CellVerticalAlignment { Bottom, Center, Top }
public enum CellBorders { None, Start, End, Top, Bottom }        // [Flags]
public readonly record struct SheetColumns(int First, int Last, double Width, bool Hidden);
public readonly record struct SheetRow(int Row, double Height, bool Hidden);
public readonly record struct CellRange(int FirstRow, int FirstColumn, int LastRow, int LastColumn);
```

- **Una celda son 24 bytes**, sin referencias: un arreglo de structs que el recolector no recorre. En `Value` va el
  número, o el índice de la cadena en `Strings` para texto y errores. 4 millones de celdas son 96 MB.
- **Solo están las celdas con valor o con formato**, en orden de fila y columna. La app busca por bisección.
- **Las cadenas y los estilos son del libro**, compartidos por todas sus hojas.
- **Tamaños en puntos.** Los colores ya resueltos (tema, paleta indexada y tinte) a ARGB.
- **Genérico, no de Excel.** Un visor de ODS entregaría lo mismo.
- `OpenViewResult` gana el caso `SheetView`.

### 3. Leer el paquete

- **Reconocerlo:**
  - ZIP con una parte bajo `xl/` entre las cabeceras locales de los primeros 8 KiB: confianza 90;
  - ZIP con nombre `.xlsx`, `.xlsm`, `.xltx` o `.xltm`: confianza 60;
  - archivo compuesto OLE con uno de esos nombres: confianza 60 (así se cifran);
  - un `.xlsb` no se reconoce: sus partes van bajo `xl/` pero son binarias.
- **La parte principal** se busca por la relación `officeDocument` y se confirma por su tipo de contenido. Un libro
  binario renombrado, o un documento de Word, responde `Unsupported`. Las hojas de gráfico se saltan; un libro sin
  ninguna hoja de celdas responde `Unsupported`.
- **Código compartido con el visor de Word.** El paquete, las relaciones, el flujo con tope y la lectura segura de
  XML pasan a `plugins/Shared/Ooxml/`, y cada plugin los compila dentro de su ensamblado (`<Compile Include>`), no
  como biblioteca. Un ensamblado compartido entre dos plugins colectibles sería otro contrato que versionar; el
  código duplicado en dos ensamblados no lo es, porque ningún tipo cruza de uno a otro.
- **Tipos de celda:**
  - cadena compartida (`s`), en línea (`inlineStr`) y resultado de fórmula (`str`);
  - booleano (`b`), error (`e`), fecha ISO 8601 (`d`) y número;
  - de una fórmula se toma el último resultado guardado. Una fórmula sin resultado guardado (las escribe así alguna
    biblioteca) no tiene valor: se ve vacía, como en cualquier visor que no calcula;
  - un texto vacío es un valor, como en una hoja de cálculo: no muestra nada, pero el texto de la celda anterior no
    pasa por encima de él (una fórmula `=""` es la forma habitual de cortar ese desborde);
  - `_xHHHH_` se decodifica; las guías fonéticas (`rPh`) no se muestran.
- **Estilos:** formatos de número propios e integrados, fuentes, rellenos, bordes, alineación, sangría y ajuste de
  texto. Un relleno con trama se ve del color de su frente, y uno degradado del color de su primer punto. Los colores de tema se leen de la parte de tema, con el cambio de orden que hace el formato
  (`lt1`, `dk1`, `lt2`, `dk2` en las celdas; `dk1`, `lt1`, `dk2`, `lt2` en el tema). El tinte se aplica en HSL.
- **Los formatos integrados que dependen del idioma** (14 y 22: fecha corta; 5 a 8: moneda) se escriben con la
  cultura del usuario, como lo hace una hoja de cálculo. El plugin corre en el proceso de la app, con su cultura.
- **Anchos de columna**, de caracteres a puntos con la fórmula de la especificación y un dígito de 7 píxeles:
  `px = trunc((256·w + trunc(128/7)) / 256 · 7)`. Sin ancho, `baseColWidth` (8 por omisión) da 48 pt.
- **Límites:**
  - el archivo entero en memoria, hasta 256 MiB;
  - 4 millones de celdas por libro. Al llegar al tope, la hoja se corta después de una fila completa y queda marcada
    `Truncated`; la ventana lo dice. Una hoja se lee como flujo con `XmlReader` y no se rechaza por el tamaño que
    declara: se corta igual al llegar a 252 MiB de XML descomprimido (4 MiB antes del tope de parte);
  - 4 millones de cadenas compartidas (si no, `Unsupported`), 65 536 estilos, 100 000 rangos combinados, 4096 hojas;
  - la cancelación se mira cada 4096 filas.
- **Lo que no se lee:** las cachés de tablas dinámicas (en el libro más grande de esta máquina pesan más de 500 MB
  descomprimidas), los dibujos, los comentarios y el formato condicional.
- **Excepciones de frontera:** las mismas dos que el visor de Word (ADR 0038 §3), atrapadas en
  `XlsxFileViewer.Parse`.

### 4. Formatear (ECMA-376 §18.8.31)

`CellFormat.Parse` lee un código una vez; la vista guarda uno por estilo.

- **Secciones:** hasta cuatro (positivo, negativo, cero, texto), y condiciones (`[>=100]`). Con condiciones, una
  sección sin condición propia lleva el signo menos.
- **Colores** (`[Red]`, `[Color10]`), literales entre comillas, `\x`, `_x` (un espacio del ancho de `x`) y `*x`
  (relleno: se ignora).
- **Números:** `0`, `#`, `?`, separador de miles, comas de escala, porcentaje, notación científica e ingeniería,
  fracciones (`# ?/?`, `# ??/16`), y `General` (11 caracteres, como una hoja de cálculo).
- **Fechas y horas:**
  - el error del año bisiesto de 1900 (el serial 60 es el 29 de febrero que no existió);
  - el sistema de 1904;
  - tiempo transcurrido (`[h]:mm`);
  - AM/PM;
  - `[$-F800]` y `[$-F400]`: fecha larga y hora del sistema, que se reescriben con los patrones de la cultura.
- **Redondeo** a 15 cifras significativas antes de formatear, como una hoja de cálculo: `1.005` con dos decimales da
  `1.01`, no `1.00`.
- Los separadores y nombres de meses y días son los de la cultura del usuario.

### 5. La ventana

- **Una cuadrícula dibujada a mano** (`SheetGridView`), como el visor de texto: dibuja lo que está en pantalla, sin un
  objeto por celda. Las posiciones salen de `Core/Sheets/SheetAxis`, que guarda el tamaño por omisión y solo los
  tramos distintos, y responde dónde empieza una fila y qué fila hay en un punto.
- **Dibuja:**
  - encabezados de columna (letras) y de fila (números);
  - filas y columnas fijas, con su línea;
  - líneas de cuadrícula (si la hoja las muestra), rellenos y bordes;
  - rangos combinados, como una sola celda;
  - el texto con su fuente, tamaño, color y alineación. Sin alineación propia, el texto va al inicio, los números al
    final y los booleanos y errores al centro;
  - un texto que no cabe pasa sobre las celdas vacías siguientes;
  - un número que no cabe se muestra como `####`;
  - un texto con ajuste se parte en líneas dentro de la celda.
- **La tipografía es la de la app**, reducida para que un dígito mida lo que mide en la fuente por omisión de una
  hoja de cálculo (7 píxeles a 11 pt). Los anchos de columna se cuentan en esos dígitos: con una fuente más ancha, lo
  que cabe en la hoja original se vería como `####`.
- **Dirección:** la cuadrícula sigue la de la hoja, no la de la interfaz. En una hoja de derecha a izquierda, la
  columna A está a la derecha. Las pestañas y el pie siguen la de la interfaz.
- **Hojas:** una pestaña por hoja visible. Las ocultas no se muestran; un libro que solo tiene hojas ocultas las
  muestra todas.
- **Teclas:**
  - flechas, Tab: mover la selección (saltando filas y columnas ocultas, y saliendo de un rango combinado);
  - RePág/AvPág: una pantalla;
  - Ctrl+RePág/AvPág: hoja anterior y siguiente;
  - Ctrl+Inicio y Ctrl+Fin: primera celda y última con contenido;
  - Ctrl+C: copia el valor de la celda como se ve;
  - `+`, `−` y `0`: zoom;
  - Esc, F3 o F10: cerrar.
- **Pie:** la dirección de la celda y su valor completo, el formato ("XLSX"), el tamaño del archivo y el zoom.
- **Textos del catálogo:** `VERDADERO` y `FALSO` (los booleanos se escriben en el idioma del usuario, como en una hoja
  de cálculo) y el aviso de hoja cortada, con plural CLDR. La dirección de celda y los nombres de hoja no se
  traducen.

## Verificación con archivos reales

Se leyeron los 696 `.xlsx` distintos que Spotlight encuentra en este Mac fuera de OneDrive:

- **Abiertos:** los 696.
- **Valores:** se compararon 1 024 736 celdas, celda por celda, contra `openpyxl`. Se saltaron tres libros de más de
  20 MB. Las diferencias:
  - un libro con `_x000D_` en sus cadenas, que `openpyxl` no decodifica y este lector sí;
  - siete libros con celdas de texto vacío, que `openpyxl` trata como sin valor. Este lector las conserva como
    texto vacío, a propósito (§3).
- **El libro más grande** (83 MB, 458 MB de XML en una hoja, 12,5 millones de celdas) se corta en 4 millones de celdas
  en 2,1 s.
- **Comparación visual:** seis libros se revisaron en capturas de la ventana: rangos combinados, rellenos, bordes,
  alineación, formatos de moneda y porcentaje, texto ajustado y pestañas.
- **Los formatos de número** se verifican con pruebas unitarias contra el comportamiento documentado, no contra una
  hoja de cálculo en ejecución.

## Consecuencias

- **Contrato 0.12.** `OpenViewResult` gana un caso: los plugins se recompilan.
- **Plugin nuevo:** `plugins/Tekium.Commander.Plugin.XlsxViewer` (`tekium.viewer.xlsx`, carpeta `xlsx-viewer`).
- **No se ve:**
  - gráficos, imágenes y formas;
  - formato condicional, validación, comentarios;
  - las tramas y los degradados (se ven de un solo color), los estilos de borde (todos se ven como línea fina);
  - fórmulas: se ve su último resultado guardado;
  - el texto girado;
  - las fuentes del libro: se usan las de la app;
  - en una hoja cortada, los rangos combinados que empiezan después del corte.
- **No se abre:** el `.xls` binario anterior a 2007, el `.xlsb`, ni un libro con contraseña.
- **Pendiente:**
  - buscar en el libro;
  - seleccionar un rango y copiarlo como texto separado por tabuladores;
  - ODS y CSV, con el mismo modelo.
