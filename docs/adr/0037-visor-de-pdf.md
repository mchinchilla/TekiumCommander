# 0037 — Visor de PDF

**Estado:** aceptada · 2026-12-03

## Contexto

Tercer visor, con el planteamiento de los ADR 0035 y 0036: el plugin reconoce el archivo y entrega un modelo; la app
lo dibuja. Con el PDF hay una diferencia de fondo: la app no tiene con qué dibujarlo. Skia decodifica imágenes, pero
no interpreta PDF, y no hay un motor de PDF administrado y maduro. Hay que traer uno nativo.

## Decisión

### 1. Motor: PDFium, dentro del plugin

- **PDFium** es el motor de PDF de Chromium. Licencia BSD-3, con bibliotecas de terceros de licencias permisivas
  (FreeType, libjpeg-turbo, OpenJPEG, lcms, zlib, libpng, ICU, HarfBuzz…).
- **Los binarios** salen de `bblanchon.PDFium.{macOS,Linux,Win32}` 160.0.8193 (pdfium-binaries, Apache-2.0). Son
  bibliotecas nativas sin código administrado, bajo `runtimes/<rid>/native/`.
- **Las llamadas** son enlaces propios con `LibraryImport` (`Pdfium.cs`), solo las 13 funciones que hacen falta. No
  se usa un envoltorio administrado: ninguno se revisó contra el invariante 1.
- **Licencias:** `packaging/licenses/PDFium.txt` reúne la de pdfium-binaries, la de PDFium y la de cada biblioteca que
  lleva dentro. Viaja en `licenses/` con la app.
- **Tamaño:** suma unos 7,3 MB en macOS arm64 y 7,5 MB en Windows x64 (la biblioteca de un solo RID).

**El motor va dentro del plugin, no en la app.** Es el primer plugin con una biblioteca nativa, y el ADR 0036 había
dejado sin probar si eso funciona en un contexto colectible. Se probó (`NativePluginTests`), con el `PluginHost` real:

- `"pdfium"` se resuelve por el `.deps.json` del plugin (`PluginLoadContext.LoadUnmanagedDll`);
- el plugin dibuja una página, se descarga, su contexto se recolecta, y al cargarlo de nuevo vuelve a dibujar.

La biblioteca nativa queda cargada en el proceso después de descargar el plugin: .NET no descarga código nativo.
Para eso, el módulo implementa `IAsyncDisposable` y llama a `FPDF_DestroyLibrary`, que libera el estado global de
PDFium. La siguiente carga lo inicializa otra vez.

### 2. El documento: el archivo entero en memoria nativa

PDFium lee el archivo en cualquier posición y de forma sincrónica. Los proveedores son asíncronos, y una entrada
comprimida de un `.zip` solo se lee en orden. Por eso el plugin lee el archivo entero a memoria nativa
(`NativeMemory`), que no se mueve mientras PDFium la usa, y abre el PDF desde ahí (`FPDF_LoadMemDocument64`):

- funciona igual en disco, dentro de un `.zip` o por SFTP;
- el handle del proveedor se devuelve apenas se leyó;
- **límite: 512 MiB**. Un PDF más grande no se abre. Los libros escaneados llegan a unos cientos de MB.
- **Limitación conocida:** un PDF grande por SFTP no muestra nada hasta leerse entero, y esa lectura no se puede
  cancelar desde la interfaz. La app abre el archivo en el pool, así que la ventana principal no se congela mientras.

**Reconocerlo:** `%PDF-` al principio del archivo es una firma, confianza 90. Los lectores aceptan el encabezado en
cualquier parte del primer kilobyte, pero ahí la confianza baja a 15, por debajo del 20 del texto. Así, un archivo de
texto que menciona `%PDF-` (el código fuente de este plugin, por ejemplo) se sigue abriendo como texto, y un PDF real
con basura delante, que es binario y el visor de texto rechaza, se abre como PDF.

**PDFium no es seguro entre hilos**, ni siquiera entre documentos distintos. Un solo candado para todo el proceso
(`PdfiumLibrary.Gate`) rodea cada llamada. Cerrar el documento espera a que termine de dibujarse la página en curso.

### 3. Contrato 0.10: documentos paginados

El modelo es genérico, no de PDF. Sirve para cualquier formato que el plugin sepa dibujar por páginas (XPS, TIFF de
varias páginas, presentaciones…):

```csharp
public readonly record struct PageSize(double Width, double Height);   // en puntos, ya derecha (/Rotate aplicado)

public interface IPageDocument : IAsyncDisposable
{
    string FormatName { get; }                 // "PDF": un identificador, no se traduce
    long Length { get; }
    IReadOnlyList<PageSize> Pages { get; }     // nunca vacía
    ValueTask<PageRenderResult> RenderAsync(int index, int width, int height, Memory<byte> pixels, CancellationToken ct);
}

public readonly record struct PageView(IPageDocument Document);
public union PageRenderResult(PageRendered, Unreadable, Failed, Cancelled);
public union OpenViewResult(TextView, ImageView, PageView, NotFound, ...);
```

- **Los píxeles son de la app:** BGRA de 32 bits, premultiplicado, filas de arriba abajo sin relleno. El plugin dibuja
  sobre blanco.
- **`RenderAsync` puede bloquear** el hilo que la llama: la app la llama desde el pool.
- **Contraseña:** un PDF protegido responde `Unreadable(Encrypted)`. Todavía no hay forma de pedir la contraseña.

### 4. La ventana

- **Las páginas van en columna**, una debajo de otra. Se dibujan solo las visibles, y cada una se pide al ancho en
  píxeles de dispositivo con que se muestra.
- **Caché:** se guardan 12 páginas dibujadas. Mientras llega una más nítida, se muestra la anterior escalada.
- **Límite por página:** 16 millones de píxeles (64 MB). Si el zoom pide más, la página se dibuja más chica y se escala.
- **Zoom:** ajustada al ancho al abrir. El 100 % es el tamaño real, 96 píxeles por cada 72 puntos.
- **Las páginas nunca se reflejan** en una interfaz de derecha a izquierda.
- **Teclas:**
  - RePág/AvPág y Espacio: página anterior y siguiente;
  - Inicio/Fin: principio y final del documento;
  - flechas y rueda: desplazarse;
  - `+` y `−` (también Ctrl+rueda): zoom;
  - `0`: ajustar al ancho;
  - `1`: tamaño real;
  - Esc, F3 o F10: cerrar.
- **Pie:** el formato, "Página N de M" (la página en el centro de la vista), el tamaño del archivo y el zoom.

### 5. Descarga de plugins

Al contrario que una imagen, el documento es del plugin mientras la ventana está abierta. Descargar el plugin de PDF,
o el del `.zip` donde está el archivo, cierra antes la ventana (ADR 0035 §7). Las pruebas lo verifican, con el
contexto recolectado, en los dos casos.

### 6. Empaque

- **Al compilar sin RID** (pruebas, `dotnet run`), el plugin lleva `runtimes/<rid>/native/` de todos los sistemas, y
  la copia de plugins del `Host` es recursiva.
- **Al publicar con `-r`**, el plugin se compila para ese RID y la biblioteca queda en la raíz de su carpeta. Solo va
  la de ese sistema.
- **Los scripts de empaque** exigen `plugins/pdf-viewer/` con su biblioteca (`libpdfium.dylib`, `libpdfium.so` o
  `pdfium.dll`) y `licenses/PDFium.txt`.

## Verificación con archivos reales

Se abrieron con el plugin los 592 PDF que Spotlight encuentra en este Mac, y se dibujó la primera página de cada uno:

- **Abiertos y dibujados sin error:** 583.
- **Número de páginas:** coincide con el de Spotlight (`kMDItemNumberOfPages`) en los 113 que Spotlight sabe contar.
- **Rechazados:**
  - 5 son gzip con nombre `.pdf`;
  - 2 empiezan con `%PDF-1.4` seguido de ceros: dañados, y Spotlight tampoco los lee;
  - 2 son el archivo de prueba protegido con contraseña.

Una página de `/usr/share/doc/bash/article.pdf` se ve igual que la miniatura de Quick Look.

## Consecuencias

- **Contrato 0.10.** `OpenViewResult` gana un caso: los plugins se recompilan.
- **Plugin nuevo:** `plugins/Tekium.Commander.Plugin.PdfViewer` (`tekium.viewer.pdf`, carpeta `pdf-viewer`).
- **Primera dependencia nativa en un plugin.** El mecanismo queda probado para los que vengan (por ejemplo un visor de
  HEIC o de Office).
- **Pendiente:**
  - pedir la contraseña de un PDF protegido;
  - buscar texto y seleccionarlo (PDFium lo permite: `FPDFText_*`);
  - índice y enlaces internos;
  - PDF de más de 512 MiB, leyendo por posición con `FPDF_LoadCustomDocument` en lugar de cargar el archivo entero.
