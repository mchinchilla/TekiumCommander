# 0035 — Visores como plugins y el visor de texto

**Estado:** aceptada · 2026-12-03

## Contexto

F3 estaba en la barra de teclas, deshabilitada "hasta los plugins de visores". El pedido es empezar por el **visor de
texto**:

- debe abrir todo lo que se pueda leer como texto (`.txt`, `.lua`, `.cs`, `.cshtml`, `.html`, `.php` y el resto);
- debe ser inteligente para decidirlo;
- detrás vienen imágenes, PDF, `.docx`, `.xlsx` y otros, con el mismo planteamiento.

`CLAUDE.md` dejaba los visores para después de M6 y M6 sigue en curso. Se adelantan por pedido del usuario. El resto
del alcance sigue igual: el editor, la terminal y la sincronización vienen después.

Hay tres restricciones que ya existen:

- **`Abstractions` no referencia nada** (PLAN §2). Un plugin solo comparte ese ensamblado con la app
  (`PluginLoadContext.Shared`).
- **Un plugin se descarga** y su contexto debe recolectarse (ADR 0020). Nada suyo puede quedar vivo en la app.
- **Los archivos no siempre están en el disco local.** También están dentro de un `.zip` (ADR 0016) o en un servidor
  SFTP (ADR 0022), y pueden pesar varios GB.

## Decisión

### 1. El plugin entrega datos; la app los dibuja

Un visor **no entrega un control de Avalonia**:

- `Abstractions` no puede nombrar tipos de Avalonia.
- Si el plugin cargara su propia copia de Avalonia, sus controles no serían los de la ventana. Si la compartiera,
  Avalonia pasaría a ser parte del contrato, y cada versión de Avalonia rompería todos los plugins.

El reparto queda así:

- **El plugin** reconoce el archivo y lo convierte en un **modelo de contenido**. Para el texto, el modelo es un
  documento de líneas.
- **La app** tiene una vista por tipo de modelo y la dibuja con bindings compilados, en su propio tema y en su idioma.

Así, todo el texto visible sale del catálogo de la app (invariante 8), y un visor nuevo de imágenes, PDF u hojas de
cálculo es un plugin más que aporta un modelo.

### 2. El contrato (0.8)

En `Tekium.Commander.Abstractions.Viewing`:

```csharp
public interface IFileViewer
{
    ViewerMatch Match(ViewerProbe probe);                                              // síncrono, solo sobre la cabeza
    ValueTask<OpenViewResult> OpenAsync(ViewerSource source, CancellationToken ct);
}

public readonly record struct ViewerProbe(string FileName, long Length, ReadOnlyMemory<byte> Head);   // ≤ 8 KiB
public readonly record struct ViewerSource(IFileSystemProvider Provider, VfsPath Path, ViewerProbe Probe);

public union ViewerMatch(NoMatch, Matched);         // Matched(int Confidence), de 1 a 100
public union OpenViewResult(TextView, NotFound, NotAFile, Denied, Locked, Unreadable, Unavailable, Failed, Cancelled);

public interface ITextDocument : IAsyncDisposable
{
    string EncodingName { get; }    // "UTF-8", "UTF-16LE": un identificador, no se traduce (invariante 11)
    long Length { get; }
    ValueTask<TextIndexResult> IndexAsync(int lines, CancellationToken ct);              // TextIndexed(LineCount, IsComplete)
    ValueTask<TextReadResult> ReadLinesAsync(int first, int count, int maxChars, CancellationToken ct);   // LinesRead(IReadOnlyList<string>)
}
```

Además, `IModuleRegistry.AddViewer(IFileViewer)`. No devuelve resultado: varios visores conviven y no hay nada que
pueda chocar.

Sobre cómo crecerá el contrato:

- **Un modelo nuevo es un caso nuevo de `OpenViewResult`** (`ImageView`, `PagesView`, `SheetView`).
- Agregar un caso a una union pública rompe a los plugins (ADR 0007). Mientras `Major` sea 0 el host exige el `Minor`
  exacto, así que el costo es el mismo que el de cualquier adición: recompilar.
- Por eso no se declaran ahora modelos que nadie implementa. Se diseñan cuando llegue su visor, contra un archivo real.

### 3. Elegir el visor

`Core` (`FileViewing`) resuelve F3 sobre la entrada del cursor:

1. **`StatAsync`:** si no es un archivo, se informa `NotAFile`. Una carpeta no abre un visor.
2. **Se lee la cabeza una sola vez** (hasta 8 KiB) con `OpenReadAsync`, a través del proveedor. Funciona igual dentro
   de un `.zip` o por SFTP: nunca se usa `File.*`.
3. **Se le pregunta a cada visor.** Gana la mayor confianza; si empatan, el que se registró primero. Si nadie
   reconoce el archivo, `NoViewer`.
4. **Se abre con el ganador.**

`Match` no hace I/O y no reserva nada: la decisión se toma con lo que ya está en memoria. Así, la regla de
"ningún plugin corre para archivos que no le tocan" (ADR 0016) se mantiene: solo corre la comparación de bytes.

La escala de confianza es una convención para que los visores futuros se ordenen sin conocerse entre sí:

| Confianza | Qué significa | Ejemplo |
|---:|---|---|
| 90 | La firma del formato (número mágico) | PNG, `%PDF-`, ZIP de Office |
| 70 | Un formato de texto con visor propio, por nombre y contenido (ADR 0051) | `README.md` que es texto |
| 60 | El contenido lo confirma y el nombre es del formato | `informe.cs` que es texto |
| 20 | Solo el contenido lo confirma | `Makefile`, `.env`, una extensión desconocida que es texto |

Un `.svg` es texto (60) hasta que un visor de imágenes lo reclame con más confianza. Elegir sigue siendo una decisión
de la app, no de los visores.

### 4. Qué es texto: el contenido manda, el nombre solo ayuda

`TextSniffer` (en el plugin) decide sobre la cabeza, en este orden:

1. **BOM:** UTF-8, UTF-16LE/BE y UTF-32LE/BE son texto, sin más preguntas.
2. **Firmas binarias conocidas:** PDF, ZIP (y con él los formatos de Office), PNG, JPEG, GIF, WebP, ELF, Mach-O, PE,
   gzip, 7z, RAR, SQLite y clases de Java no son texto, aunque su cabeza parezca ASCII (`%PDF-1.7`).
3. **UTF-16 sin BOM:** muchos ceros, todos en posiciones pares o todos en impares, y ningún carácter de control fuera
   de los de texto.
4. **Un byte cero** en cualquier otro caso: es binario. Ni la extensión `.txt` lo cambia.
5. **UTF-8 válido** (tolerando una secuencia cortada al final de la cabeza): es UTF-8.
6. **Cualquier otra cosa** se lee como **Windows-1252** si menos del 5 % de los bytes son de control (fuera de
   tabulador, saltos de línea, avance de página y escape). Es la codificación heredada más común en archivos de texto
   viejos, y en ella todo byte es un carácter.

La extensión o el nombre (`KnownTextNames`: unas 250 extensiones de código, marcado, configuración y datos, más
nombres como `Makefile`, `Dockerfile`, `LICENSE` o `.gitignore`) solo suben la confianza de 20 a 60. Un BOM también la sube a 60, porque es casi una firma. Así se abre texto
con cualquier nombre y nunca se muestra basura binaria con nombre de texto.

Un archivo vacío es texto UTF-8 de cero líneas.

### 5. Archivos grandes: nunca se leen enteros

`TextDocument` lee siempre por el proveedor, en bloques de 64 KiB del `ArrayPool`:

- **Índice disperso.** Se guarda la posición de una línea de cada 64 (8 bytes por cada 64 líneas). Un log de 2 GB con
  30 millones de líneas ocupa ~3,7 MB de índice, no 240 MB.
- **Índice incremental.** La app pide las líneas que necesita y el resto se indexa en segundo plano por tramos. La
  primera pantalla aparece sin esperar el final del archivo, y la barra de desplazamiento crece mientras se indexa.
- **Cada `ReadLinesAsync`** salta al punto de control anterior, avanza a lo sumo 63 líneas y decodifica solo las
  pedidas.
- **Líneas largas.** Se recortan a `maxChars` caracteres al decodificar. Un `.js` minificado de 5 MB en una línea no
  crea una cadena de 5 MB.
- **Saltos de línea.** Se reconocen `\n` y `\r\n` (el `\r` se quita). El `\r` solo, de Mac clásico, queda como
  limitación conocida.
- **Lectura por posición.** La ofrecen el disco local, SFTP y una entrada de un `.tar` (`IRandomAccessReadHandle`).
  Una entrada comprimida de un `.zip` solo se lee en orden. Para esa:
  - el índice y la pantalla llevan cada uno su propio cursor, así que uno no manda al otro al principio;
  - volver atrás reabre el archivo y lo descomprime desde el comienzo hasta ese punto. Es correcto, pero subir en un
    archivo grande dentro de un `.zip` cuesta más que en disco.
- **Un hilo a la vez.** Una sola operación del documento corre a la vez (`SemaphoreSlim`).
  - La app llama al documento desde el pool, nunca desde el hilo de la UI: una lectura local termina enseguida, y sin
    eso todo el índice correría en el hilo de la UI antes de mostrar la ventana.
  - El indexado de fondo se intercala con las lecturas por tramos.
- **El archivo queda abierto** mientras se ve. En Windows el disco local lo abre compartido solo para lectura, así que
  mientras el visor esté abierto, mover o borrar ese archivo responde `Locked`. Es una limitación conocida.

### 6. La ventana del visor

- **Ventana propia, no modal.** Varias pueden estar abiertas a la vez, como en Total Commander.
- **Teclas:** se cierra con Esc, F3 o F10. ↑↓, RePág/AvPág (también Espacio), Inicio/Fin para ir al principio o al final, y ←→ para lo horizontal (con Ctrl, de 16 en 16 columnas),
  además de la rueda.
- **Dibujo.** Un control propio pinta solo las líneas visibles, con la fuente monoespaciada (ADR 0027). Un `ListBox`
  virtualizado guarda una fila por elemento creado, y un arreglo de filas por línea no escala a millones de líneas.
- **Caché.** La app guarda unos pocos bloques de 128 líneas ya decodificados.
- **Pie de la ventana:** codificación, tamaño y número de líneas (con pluralización CLDR, invariante 9). Mientras
  indexa, el número de líneas se marca como provisional.

Sin resaltado de sintaxis por ahora. No se pidió, y una gramática por lenguaje es un proyecto en sí; puede llegar
después como parte del visor de texto, sin tocar el contrato.

### 7. Descargar un plugin con visores abiertos

Un visor abierto retiene objetos de más de un módulo:

- el documento, del módulo del visor;
- el archivo abierto, del proveedor que lo sirve. Si el archivo está dentro de un `.zip`, ese proveedor es el del
  plugin de archivos comprimidos.

Por eso `FileViewing` anota en cada visor la lista de módulos: el del visor y el dueño de cada esquema en la cadena
de la ruta. `AppPlugins.UnloadAsync` cierra todo visor que dependa del plugin que se descarga y espera a que se deseche
su documento antes de pedir la descarga. Es lo mismo que ya pasa con los paneles dentro de un `.zip` (ADR 0020).

Al cerrarse, el visor suelta su referencia al documento. Así, aunque Avalonia retenga un rato la ventana cerrada, el
contexto del plugin se recolecta. Las pruebas lo verifican para el visor de texto y para un archivo dentro de un
`.zip`.

## Consecuencias

- **Contrato 0.8:** `IModuleRegistry.AddViewer` y el espacio `Viewing`. Los plugins existentes se recompilan, como en
  cada `Minor` mientras `Major` sea 0.
- **Plugin nuevo:** `plugins/Tekium.Commander.Plugin.TextViewer` (`tekium.viewer.text`, carpeta `text-viewer`).
  - Usa `CodePagesEncodingProvider` para Windows-1252, que viene con el runtime: no agrega dependencias.
  - No usa reflection, aunque como plugin no está obligado a ser compatible con AOT.
- **F3 se habilita** en la barra de teclas y en el teclado.
- **Pendiente, cada uno con su propio ADR:**
  - imágenes (con el caso `ImageView`);
  - PDF y documentos de Office;
  - elegir la codificación a mano;
  - ajuste de línea;
  - ~~búsqueda dentro del visor~~ (hecho: ADR 0061);
  - resaltado de sintaxis.
