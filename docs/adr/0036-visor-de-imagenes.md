# 0036 — Visor de imágenes

**Estado:** aceptada · 2026-12-03

## Contexto

El ADR 0035 dejó los visores como plugins: el plugin reconoce el archivo y entrega un modelo; la app lo dibuja. El
siguiente es el de imágenes, con el mismo planteamiento.

Hay una diferencia con el texto. Para mostrar texto, el plugin decodifica los bytes, y la app solo dibuja cadenas.
Para mostrar una imagen hay que decodificar píxeles, y eso exige un códec:

- **Un códec dentro del plugin** sería, en la práctica, SkiaSharp: una biblioteca nativa que la app ya carga para
  dibujar. Una segunda copia de su parte administrada dentro de un contexto colectible compartiría la biblioteca nativa
  con la de la app. No se probó si eso se descarga bien; no hace falta averiguarlo si el plugin no trae códec. (El
  ADR 0037 probó después una biblioteca nativa en un plugin, PDFium: carga, se descarga y vuelve a cargar. Para las
  imágenes sigue sin hacer falta.)
- **La app ya tiene a Skia** (Avalonia.Skia), que decodifica PNG, JPEG, GIF, BMP, WebP e ICO en los tres sistemas.

## Decisión

### 1. El plugin reconoce y describe; la app decodifica

- **El plugin** reconoce el formato por su firma y lee de sus cabeceras el ancho, el alto y la orientación EXIF, sin
  decodificar un solo píxel. Entrega un `IImageDocument`: esa descripción más el contenido codificado, leído por el
  proveedor (en disco, dentro de un `.zip` o por SFTP).
- **La app** lee el contenido, lo decodifica con Skia y lo muestra. Apenas termina de leer, desecha el documento: la
  imagen ya decodificada es de la app, así que un visor de imagen abierto no retiene objetos del plugin.

```csharp
public enum ImageEncoding { Png, Jpeg, Gif, Bmp, WebP, Ico }   // lo que la app sabe decodificar
public enum ImageOrientation { Normal = 1, FlipHorizontal, Rotate180, FlipVertical, Transpose, Rotate90, Transverse, Rotate270 }  // EXIF 1–8

public interface IImageDocument : IAsyncDisposable
{
    ImageEncoding Encoding { get; }
    int Width { get; }                    // píxeles tal como están guardados, antes de la orientación
    int Height { get; }
    ImageOrientation Orientation { get; }
    long Length { get; }
    ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken ct);   // el archivo codificado, en orden
}

public readonly record struct ImageView(IImageDocument Document);
public union OpenViewResult(TextView, ImageView, NotFound, ...);   // contrato 0.9
```

`ImageEncoding` es la lista de formatos que la app decodifica, no la de formatos que existen. Un formato que Skia no
lee (TIFF, HEIC, AVIF, PSD) llegará con su propio plugin, que lo decodificará él mismo a píxeles y lo entregará con
un caso nuevo (`PixelImage`), sin traer un códec nativo a la app.

### 2. Reconocer

La firma basta y no hace falta leer más que la cabeza, así que `Match` responde 90 (ADR 0035 §3) para:

| Formato | Firma |
|---|---|
| PNG | `89 50 4E 47 0D 0A 1A 0A` |
| JPEG | `FF D8 FF` |
| GIF | `GIF87a`, `GIF89a` |
| BMP | `BM` y un tamaño de cabecera DIB conocido (12, 40, 52, 56, 108, 124) |
| WebP | `RIFF` … `WEBP` |
| ICO | `00 00 01 00` y entre 1 y 255 imágenes |

El visor de texto ya rechaza esas firmas (ADR 0035 §4), así que no compiten.

`.svg` sigue abriéndose como texto. Mostrarlo como imagen exige un renderizador de SVG, y todavía no se evaluó
ninguno contra las reglas del proyecto (sin reflection, descargable). Queda pendiente.

### 3. Describir: las cabeceras

- **Ancho y alto:**
  - PNG: el bloque `IHDR`.
  - GIF: la pantalla lógica.
  - BMP: la cabecera DIB; un alto negativo significa que las filas van de arriba abajo.
  - WebP: el bloque `VP8 `, `VP8L` o `VP8X`.
  - ICO: la entrada más grande (0 significa 256).
  - JPEG: el primer marcador SOF.
- **JPEG pide leer más allá de la cabeza.** Un bloque EXIF puede ocupar hasta 64 KiB antes del SOF. El plugin
  recorre los marcadores con una lectura en orden, hasta el SOF o hasta 1 MiB, y nunca toca los datos comprimidos.
- **La orientación EXIF** se lee del IFD0 (etiqueta `0x0112`) en el `APP1` de un JPEG. Los demás formatos se muestran
  como están guardados.
- **Cabeceras incoherentes:** si las dimensiones no se pueden leer o son 0, el resultado es
  `Unreadable(Damaged)`, no una excepción.

### 4. Decodificar y mostrar (la app)

Antes de decodificar se aplican límites, para que una imagen enorme no cueste gigabytes. Se fijaron midiendo la
memoria residente máxima de un proceso que decodifica una imagen de 10 000 × 6 000 (60 MP) en Apple Silicon:

| Decodificación | JPEG | PNG |
|---|---|---|
| Entera (60 MP, 240 MB de mapa de bits) | ~300 MB | ~300 MB |
| Reducida a 4 000 de ancho (`Bitmap.DecodeToWidth`) | ~135 MB | ~420 MB |

Skia reduce un JPEG mientras lo decodifica, pero un PNG lo decodifica entero y después lo reduce: el pico es mayor
que sin reducir. De ahí:

- **Archivo de más de 256 MiB, o imagen de más de 100 millones de píxeles:** no se lee ni se decodifica. La ventana
  lo dice con las dimensiones. En el límite, una imagen de 10 000 × 10 000 reducida a 50 MP llega a un pico de unos
  800 MB si es PNG y unos 490 MB si es JPEG (memoria residente del proceso, contra unos 60 MB en reposo). Ese pico dura
  lo que dura la decodificación; lo que queda es el mapa de bits reducido, 200 MB.
- **Hasta 50 millones de píxeles** (una foto de teléfono de 48 MP cabe): se decodifica entera, y el 100 % es el 100 %
  real.
- **Entre 50 y 100 millones:** se decodifica al ancho que entra en 50 millones. El pie de la ventana dice el tamaño
  original, y el zoom se cuenta contra él.

La lectura y la decodificación corren en el pool, nunca en el hilo de la UI.

Skia no aplica la orientación EXIF: un JPEG con orientación 6 decodifica con el ancho y el alto guardados. Por eso
la app gira la imagen al dibujarla.

Avalonia avisa de una imagen que no puede decodificar con `ArgumentException` ("Unable to load bitmap from provided
data"), igual para basura que para un JPEG cortado a la mitad. `ImageDecoding` atrapa solo ese tipo, y solo alrededor
de la llamada al decodificador. Lo convierte en un resultado (`ImageUndecodable`), como el lector de ZIP con
`InvalidDataException` (ADR 0017): es el borde con una biblioteca que no tiene otro modo de decirlo. Un PNG cortado
a la mitad, en cambio, decodifica sin error, con lo que alcanzó a leer.

**Ventana:**

- Fondo oscuro neutro; la imagen centrada y con la orientación EXIF ya aplicada.
- **Ajustar a la ventana** al abrir, sin agrandar nunca una imagen más chica que la ventana. El 100 % es un píxel de
  la imagen por píxel lógico de la pantalla.
- **La imagen nunca se refleja** en una interfaz de derecha a izquierda: es contenido del archivo. El pie sí sigue la
  dirección de la interfaz.
- **Teclas:**
  - `+` y `−` (también Ctrl+rueda): zoom por pasos, de 5 % a 1600 %;
  - `0`: ajustar a la ventana;
  - `1`: tamaño real;
  - flechas y rueda: desplazarse;
  - Esc, F3 o F10: cerrar.
- **Pie:** el formato (un identificador, no se traduce), las dimensiones originales, el tamaño del archivo y el zoom
  actual.
- **GIF animado:** se ve el primer cuadro.

### 5. Descarga de plugins

El documento se desecha apenas se leyó, así que un visor de imagen solo depende de un plugin mientras lee. Anota los
módulos como los de texto (ADR 0035 §7), pero `DependsOn` responde que no una vez soltado el documento:

- descargar el plugin del visor, o el del `.zip` donde está la imagen, cierra solo los visores que sigan leyendo;
- una imagen ya decodificada sigue abierta, y el contexto del plugin se recolecta igual. Las pruebas lo verifican con
  una imagen dentro de un `.zip`.

## Consecuencias

- **Contrato 0.9:** `ImageView`, `IImageDocument`, `ImageEncoding` e `ImageOrientation`. `OpenViewResult` gana un
  caso: los plugins se recompilan, como en cada `Minor` mientras `Major` sea 0.
- **Plugin nuevo:** `plugins/Tekium.Commander.Plugin.ImageViewer` (`tekium.viewer.image`, carpeta `image-viewer`).
  Sin dependencias: solo lee cabeceras.
- **Pendiente:**
  - pasar a la imagen anterior o siguiente de la carpeta;
  - SVG;
  - formatos que Skia no lee, cada uno como plugin que decodifica a píxeles;
  - animación de GIF y WebP;
  - metadatos EXIF más allá de la orientación.
