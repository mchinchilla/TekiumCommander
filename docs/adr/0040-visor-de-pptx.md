# 0040 — Visor de presentaciones

**Estado:** aceptada · 2026-12-04

## Contexto

Sexto visor, con el planteamiento de los ADR 0035 a 0039: el plugin reconoce el archivo y entrega un modelo; la app
lo dibuja.

Un `.pptx` es, como un `.docx` y un `.xlsx`, un ZIP de XML que la BCL lee sin dependencias. Lo que cambia es lo que
hay que dibujar:

- **Es dibujo, no texto que fluye.** Cada diapositiva es un lienzo de formas con posición, giro, geometría, relleno,
  contorno y texto propio. El texto no reflota: cada cuadro tiene su tamaño.
- **Casi nada está en la diapositiva.** Una forma hereda su posición, su estilo de texto y hasta su existencia del
  diseño (*layout*) y del patrón (*master*); los colores salen del tema por medio de un mapa de colores. Una
  diapositiva leída sin esa cadena se ve vacía o en negro sobre blanco.
- **Las geometrías son fórmulas.** Las formas predefinidas (`roundRect`, `chevron`, `donut`…) y las propias
  (`custGeom`) se describen con guías: pequeñas fórmulas sobre el ancho, el alto y los ajustes de la forma.

## Decisión

### 1. El plugin resuelve la herencia y entrega formas ya dibujables; la app solo dibuja

El plugin entrega una `Presentation`: diapositivas con elementos en puntos, ya resueltos. Nada del modelo menciona
patrones, diseños, temas ni marcadores de posición (*placeholders*):

- **La herencia, los colores de tema y las geometrías se resuelven en el plugin.** Un elemento llega con su caja,
  sus trazados en coordenadas de la caja, sus colores en ARGB y su texto con formato completo.
- **La app no conoce DrawingML.** Un visor de ODP, o de Keynote, entregaría lo mismo.
- **El modelo son datos planos:** al terminar de abrir, la presentación es de la app. Descargar el plugin, o el del
  `.zip` donde estaba el archivo, no cierra la ventana; el contexto se recolecta igual. Las pruebas lo verifican en
  los dos casos.
- **Sin dependencias:** el plugin pesa 124 KB.

### 2. Contrato 0.13

```csharp
public readonly record struct SlideView(Presentation Presentation);
public sealed record Presentation(string FormatName, long Length, double Width, double Height,
    IReadOnlyList<Slide> Slides) { bool Incomplete; }
public sealed record Slide(SlideFill? Background, IReadOnlyList<SlideElement> Elements)
{   // Hidden, Notes (párrafos)
}
public sealed record SlideElement(double X, double Y, double Width, double Height)
{   // Rotation, FlipHorizontal, FlipVertical, Geometry, Fill, Outline, Content
}
public union SlideContent(SlideText, SlideTable, SlideObject);
public union SlideFill(SolidFill, GradientFill, PictureFill);
public sealed record GradientFill(IReadOnlyList<GradientStop> Stops, double Angle) { bool Radial; (double X, double Y) Center; }
public sealed record SlideGeometry(IReadOnlyList<SlidePath> Paths);
public sealed record SlidePath(ReadOnlyMemory<PathCommand> Commands) { bool Filled, Stroked; double Shade; }
public readonly record struct PathCommand(PathVerb Verb, double X1, double Y1, double X2, double Y2, double X3, double Y3);
public enum PathVerb : byte { MoveTo, LineTo, QuadraticTo, CubicTo, Close }
public readonly record struct SlideOutline(uint Color, double Width) { Dashes, StartArrow, EndArrow }
public sealed record SlideText(IReadOnlyList<DocumentParagraph> Paragraphs) { Insets, Anchor, Wrap, Rotation }
public sealed record SlideTable(IReadOnlyList<double> ColumnWidths, IReadOnlyList<SlideTableRow> Rows);
public readonly record struct SlideObject(SlideObjectKind Kind);   // Chart, Diagram, Embedded, Media
```

- **Puntos**, con el origen en la esquina superior izquierda de la diapositiva. El giro es en grados, alrededor del
  centro de la caja; el volteo afecta a la geometría, no al texto, como en PowerPoint.
- **Un trazado se rellena par-impar** (*even-odd*): un `donut` es un círculo dentro de otro, y su agujero tiene que
  quedar vacío. `Shade` oscurece o aclara el relleno de un trazado, como pide la geometría (`darken`, `lightenLess`…).
- **El texto reutiliza `DocumentParagraph`** del visor de Word, que gana sangría, sangría de primera línea e
  interlineado. Las viñetas llegan como marcador ya escrito (`•`, `3.`, `iv)`).
- **Las imágenes reutilizan `DocumentImage`**: bytes codificados, que la app decodifica con `DocumentPictures`, como
  en el visor de Word. Una misma imagen usada en varias diapositivas es una sola instancia.
- **`SlideObject`** marca lo que ocupa lugar pero no se dibuja (§6): la app pinta un recuadro con su nombre.
- **`Incomplete`** dice que algo se dejó fuera por los topes (§3); la ventana lo avisa.
- **Las unions son tipos por valor.** `SlideFill?` y `SlideContent?` son `Nullable<union>`; el caso se lee con
  `.Value`.
- `OpenViewResult` gana el caso `SlideView`.
- **Nada de expresiones de colección de un elemento tipadas como lista** en lo que el plugin entrega: el compilador
  genera para ellas un tipo propio (`<>z__ReadOnlySingleElementList`) dentro del ensamblado del plugin, y una
  presentación abierta que lo contiene impide descargarlo. Una prueba revisa que el ensamblado no tenga tipos así.

### 3. Leer el paquete

- **Reconocerlo**, como el ADR 0039 §3:
  - ZIP con una parte bajo `ppt/` en las cabeceras de los primeros 8 KiB: confianza 90;
  - ZIP con nombre `.pptx`, `.pptm`, `.potx`, `.potm`, `.ppsx` o `.ppsm`: confianza 60;
  - archivo compuesto OLE con uno de esos nombres: confianza 60 (cifrado o `.ppt` binario: se dice cuál).
- **Código compartido con los otros dos visores de Office.** Además del paquete (ADR 0039 §3), pasan a
  `plugins/Shared/Ooxml/` lo que los tres hacían igual antes de abrir el paquete (`OfficeFile`: reconocer por las
  primeras entradas del ZIP, leer el archivo entero y explicar un archivo compuesto) y la lectura de cabeceras de
  imagen (`PictureHeader`). Se compila dentro de cada plugin, no como biblioteca.
- **La parte principal** se confirma por su tipo de contenido (`presentationml`); si no, `Unsupported`. Una
  presentación sin diapositivas, también. Los nombres de la variante *Strict* se traducen a los de *Transitional*,
  y de un `mc:AlternateContent` se toma el `Fallback`.
- **Herencia** (ECMA-376 §19.3):
  - un marcador de posición se busca en el diseño por índice, luego por tipo; en el patrón, por tipo (con `ctrTitle`
    como `title` y los de cuerpo como `body`). De ahí salen su caja y sus estilos de texto;
  - el estilo de un párrafo, de menor a mayor prioridad: `defaultTextStyle` de la presentación, `txStyles` del
    patrón, `lstStyle` del marcador en el patrón, en el diseño, en la diapositiva, y por último el párrafo y el run;
  - el color de `fontRef` de una forma pasa por encima de los colores heredados, no de los del propio texto;
  - un marcador vacío no se dibuja; los marcadores del diseño y del patrón nunca se dibujan (son plantillas), pero sí
    sus otras formas, salvo que la diapositiva o el diseño digan `showMasterSp="0"`;
  - el fondo se busca en la diapositiva, el diseño y el patrón, con `bgRef` a los rellenos de fondo del tema;
  - los colores de tema pasan por el mapa de colores del patrón, o por el que el diseño o la diapositiva redefinen,
    con sus transformaciones (`lumMod`, `shade`, `tint`, `alpha`…).
- **Geometría:**
  - unas 50 formas predefinidas escritas a mano (rectángulos redondeados y recortados, elipse, triángulos, flechas,
    estrellas, `donut`, `frame`, `arc`, conectores, nubes, las de diagrama de flujo más comunes…). **Una forma
    desconocida se dibuja como su rectángulo**: se ve dónde está y su texto, no su contorno;
  - `custGeom` con un motor de guías (`*/`, `+-`, `?:`, `at2`, `cat2`, `pin`, `sat2`…, hasta 1000 guías) y `arcTo`
    pasado a curvas cúbicas, con el barrido acotado a ±360°;
  - los grupos se aplanan (`chOff`, `chExt`, giro y volteo anidados), hasta 32 niveles.
- **Texto:** viñetas de carácter (las de Wingdings y Symbol, traducidas a Unicode), numeradas (árabigas, romanas,
  letras) y ninguna; `normAutofit` (escala de fuente y de interlineado); márgenes internos, anclaje, ajuste y texto
  vertical; mayúsculas; campos de número de diapositiva; enlaces.
- **Tablas** con su estilo de `tableStyles.xml` (encabezado, total, primera y última columna, bandas), y *Medium
  Style 2* cuando el archivo no lo trae, que es lo que hace PowerPoint. Rellenos, bordes y márgenes de celda propios;
  celdas combinadas.
- **Diagramas (SmartArt):** se dibuja la versión ya calculada que el archivo guarda (`dsp:drawing`). Sin ella,
  `SlideObject`.
- **Imágenes** con recorte, mosaico y transparencia. Una imagen de un objeto incrustado se dibuja como imagen. Una
  imagen solo en SVG no se decodifica: se ve el recuadro "no se muestra".
- **Notas:** el cuerpo de la página de notas, como párrafos.
- **Límites:**
  - el archivo entero en memoria, como los otros visores de Office;
  - 2000 diapositivas, 20 000 elementos por diapositiva, 200 000 elementos y 8 millones de caracteres en toda la
    presentación; al llegar a uno, lo que sigue se deja fuera y la presentación queda `Incomplete`;
  - 100 000 comandos por geometría.
- **Excepciones de frontera:** las mismas dos que el visor de Word (ADR 0038 §3), atrapadas en `PptxFileViewer.Parse`.

### 4. La ventana

- **Diapositivas una debajo de otra**, como las páginas del visor de PDF (`SlidesView`, modelada en `PagesView`).
  Por omisión cada una cabe entera en la ventana; 100 % es una pulgada de la diapositiva en 96 píxeles.
- **Cada diapositiva se graba una vez** en un `DrawingGroup`, en puntos, al acercarse a la vista, y se descarta al
  alejarse (se guardan las visibles y una a cada lado). `Render` solo reproduce la grabación escalada: nunca decodifica
  imágenes. Encima pinta lo encontrado y lo seleccionado, medido sobre el texto que se grabó (ADR 0068 §8).
- **Las imágenes llegan después.** Se piden al grabar; cuando una termina de decodificarse, la diapositiva se graba de
  nuevo. Se pintan con un `ImageBrush` sobre la geometría, no con `DrawImage`: una grabación no conserva lo que se
  dibuja con `DrawImage`. Una imagen que no se puede decodificar se ve como el recuadro "no se muestra" del visor de
  Word.
- **Texto:** un `FormattedText` por párrafo, con el tamaño, el color y el estilo de cada run. La tipografía es la de la
  app, como en el visor de Word: el modelo no lleva el nombre de la fuente, solo si un run es monoespaciado (se ve en
  la monoespaciada de la app). Un texto que no cabe en su cuadro se ve entero, sin recortar, como en PowerPoint: con
  otra fuente, recortar escondería texto que en el original sí cabe.
- **Copiar** (ADR 0068 §8): el texto se selecciona con el ratón; Ctrl+C (⌘C) copia y Ctrl+A (⌘A) selecciona el de todas las
  diapositivas.
- **Tablas:** una fila crece si su texto no cabe, como en PowerPoint.
- **Dirección:** la diapositiva no se refleja en una interfaz de derecha a izquierda: es el dibujo del archivo. El
  texto de derecha a izquierda de un párrafo sí va en su dirección.
- **Teclas:** AvPág y espacio (siguiente), RePág (anterior), Inicio y Fin, flechas (desplazar), `+`, `−`, `0`
  (que quepa) y `1` (tamaño real), Esc, F3 o F10 (cerrar).
- **Pie:** la ruta, el formato ("PPTX"), "Oculta" si la diapositiva lo está, "Diapositiva n de m", el tamaño del
  archivo y el zoom. Debajo de las diapositivas, las notas de la actual, si tiene.

## Verificación con archivos reales

- **Temas:** con los 52 paquetes de tema `.thmx` de Office de esta máquina se armaron presentaciones con todos sus
  diseños. Se abren todas, sin quedar `Incomplete`, en 3 a 130 ms.
- **Una presentación real** de esta máquina (10 diapositivas, 348 KB) se abre igual.
- **Comparación visual:** la primera diapositiva de seis temas (Axis, Berlin, Celestial, Dark Gradient, Ion y
  Organic) se revisó en capturas de la ventana contra las miniaturas de Quick Look, y dos diapositivas de la
  presentación real a ojo. Coinciden fondos de imagen y degradados, formas del patrón, marcadores heredados con su
  posición y giro, colores de tema, imágenes e iconos. Donde difieren, el XML le da la razón a esta vista: Quick Look
  ignora la transparencia de los degradados (Dark Gradient), pinta de blanco una banda que el tema pide oscura
  (Berlin) y endereza un cuadro de texto girado (Ion). Las otras diferencias son de fuente: ni esta vista ni Quick
  Look usan la del tema.
- **Lo que la comparación encontró y se corrigió:** un degradado radial empieza en su foco (`fillToRect`), no en el
  centro, y una imagen guardada solo como SVG (sin mapa de bits al lado) se ve como imagen que no se muestra, no
  como objeto incrustado.

## Consecuencias

- **Contrato 0.13.** `OpenViewResult` gana un caso y `DocumentParagraph` tres propiedades: los plugins se recompilan.
- **Plugin nuevo:** `plugins/Tekium.Commander.Plugin.PptxViewer` (`tekium.viewer.pptx`, carpeta `pptx-viewer`).
- **No se ve:**
  - gráficos, vídeo, audio y objetos incrustados sin imagen: un recuadro con su nombre;
  - sombras, reflejos, biseles, efectos 3D y efectos artísticos de imagen;
  - texto con efectos de WordArt (se ve como texto), texto en columnas;
  - rellenos de trama (se ven de su color de frente);
  - imágenes que el archivo guarda solo en SVG;
  - las formas predefinidas que no están entre las escritas a mano: su rectángulo;
  - las fuentes de la presentación: se usa la de la app;
  - animaciones y transiciones.
- **No se abre:** el `.ppt` binario anterior a 2007 ni una presentación con contraseña.
- **Pendiente:**
  - buscar texto en la presentación;
  - más formas predefinidas, medidas por cuántas aparecen en archivos reales;
  - ODP, con el mismo modelo.
