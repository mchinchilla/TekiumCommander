# 0043 — 7z, RAR, tar.bz2 y tar.xz con SharpCompress; tar.bz2 también se escribe

**Estado:** aceptada · 2026-12-04 · M6 · enmienda [ADR 0042](0042-empaquetadores.md)

## Contexto

El ADR 0042 dejó para un segundo paso los formatos que .NET no trae:

- 7z y RAR, solo de lectura:
  - la licencia de RAR prohíbe crearlo;
  - SharpCompress 1.0 no escribe 7z.
- `.tar.bz2` y `.tar.xz`.

Para leerlos se usa SharpCompress 1.0.0 (MIT). Antes de agregarla se revisó si usa reflection en runtime:

- su compilación `net10.0` no tiene dependencias y declara `IsTrimmable`;
- el único `Activator` sale de un `new()` genérico en el decodificador LHA.

Pero tiene tres rasgos que condicionan el diseño:

1. **Los decodificadores son síncronos.**
   - bzip2 lee el flujo de entrada byte a byte con `ReadByte`.
   - 7z manda a propósito `ReadAsync` por el camino síncrono.
   - RAR es asíncrono solo en parte.

   Sobre un archivo remoto (SFTP), cada lectura bloquearía un hilo del pool mientras espera la red.
2. **El acceso directo a una entrada de RAR no verifica nada, y en un RAR sólido está mal.** No comprueba ni el CRC-32
   ni el BLAKE2 del archivo. En un RAR sólido da `NullReferenceException` en RAR4 y, en RAR5, bytes equivocados sin
   aviso.
3. **En 7z, abrir una entrada decodifica su bloque desde el principio, sin verificar el CRC del archivo.** Con un
   bloque sólido de muchos archivos, leerlos todos decodifica el bloque una vez por archivo.

## Decisión

### 1. Un hilo propio por archivo abierto

Todo lo que toca SharpCompress corre en un `BlockingWorker`: un hilo de fondo con nombre, que atiende una cola de
trabajos.

- El hilo bloquea mientras espera la lectura de origen (`BlockingSource`, un `Stream` síncrono sobre
  `IRandomAccessReadHandle`, con un búfer de 64 KB). El pool queda libre.
- El que llama recibe un `Task` y espera sin bloquear.
- El hilo termina al cerrar la sesión. Al descargar el plugin, el módulo libera todas las sesiones y sus hilos, y el
  contexto del plugin se recolecta.

### 2. La frontera de excepciones

SharpCompress informa con excepciones lo que en este proyecto es un resultado esperado. `LibraryFailure` las convierte
en el resultado de lectura:

| Excepción | Resultado |
|---|---|
| La lectura de origen falló (`SourceFailedException`, también dentro de otra) | El resultado de esa lectura: denegado, no disponible… |
| `OperationCanceledException`, con el token cancelado | `Cancelled` |
| `CryptographicException` | `Unreadable(Encrypted)` |
| `IncompleteArchiveException`, `MultiVolumeExtractionException`, `MultipartStreamRequiredException`, `NotSupportedException` | `Unreadable(Unsupported)` |
| Cualquier otra | `Unreadable(Damaged)` |

Los `catch` generales del plugin están en el borde con la biblioteca, cada uno justificado en el código:

- donde se lista o se lee, que pasan por esta tabla;
- donde el hilo entrega la excepción al que esperaba;
- donde se cierra una sesión o un decodificador que ya falló.

La razón es que un archivo dañado hace que la biblioteca lance cualquier cosa (`InvalidOperationException("BZip2
error")`, `IndexOutOfRangeException`, `InvalidFormatException`…). Lo que entra por ahí es el contenido del archivo, no un
bug nuestro.

### 3. El contenido se verifica siempre

Un archivo dañado nunca entrega bytes equivocados como si fueran buenos.

- **7z:** `LibraryEntryReader` calcula el CRC-32 de lo que entrega. Al llegar al tamaño declarado, si no coincide con el
  del archivo, la lectura falla como `Damaged`.
- **RAR:** verifica el lector de la biblioteca, que usa el CRC-32 o el BLAKE2, según lo que guarde el archivo. Lo hace
  cuando una lectura encuentra el final, así que al llegar al tamaño declarado se lee una vez más.
  - No se puede usar la verificación propia: con BLAKE2, el `Crc` de la biblioteca son los primeros bytes del hash, y
    un RAR5 sano saldría dañado.
  - Desactivar esa lectura extra hace fallar la prueba de daño en los tres RAR. Se comprobó.

### 4. tar.bz2 y tar.xz sobre el lector de tar comprimido

El proveedor de `.tar.gz` del ADR 0042 se generaliza:

- `GzipTarFileSystem` pasa a ser `CompressedTarFileSystem`, que recibe un `IDecoder`.
- `Inflater` pasa a ser `DecodeCursor`.

Los decodificadores son:

- **gzip:** `GZipStream` de .NET, asíncrono, como antes.
- **bzip2 y xz:** `BlockingDecoder`, que pone el flujo de SharpCompress en su hilo.

bzip2 lee flujos concatenados, como los que escriben `pbzip2` y `lbzip2`.

Esquemas y sufijos:

| Esquema | Sufijos |
|---|---|
| `targz` | `.tar.gz`, `.tgz` |
| `tarbz2` | `.tar.bz2`, `.tbz2`, `.tbz` |
| `tarxz` | `.tar.xz`, `.txz` |

Se conserva el comportamiento del ADR 0042: leer en orden decodifica una sola vez después de indexar, y leer hacia
atrás vuelve a empezar.

### 5. 7z y RAR: sesiones que siguen donde quedaron

`LibraryFileSystem` es la base común de `SevenZipFileSystem` (esquema `7z`, sufijo `.7z`) y `RarFileSystem` (esquema
`rar`, sufijo `.rar`).

**La sesión.** Una `LibrarySession` es el archivo abierto con la biblioteca, en su hilo.

- Las sesiones ociosas se guardan, cuatro por proveedor, ligadas al índice del archivo.
- La sesión que indexó se queda para la primera lectura.
- Una sesión rota (daño, cancelación) se descarta, no se reusa.
- Entre las guardadas se elige la que puede seguir más adelante; si ninguna puede, cualquiera con el archivo ya
  abierto.

**7z.** Un archivo leído entero deja el decodificador de su bloque donde terminó. La siguiente entrada del mismo bloque
sigue desde ahí: descarta solo los bytes de las entradas intermedias.

- Se usa el flujo del bloque que expone la biblioteca (`IStreamStack.BaseStream()`).
- Los bloques se numeran con `IsSolid`, que la biblioteca pone en falso en el primer archivo de cada bloque.
- Las carpetas y los archivos vacíos no tienen bloque.

**RAR.** Se lista con la API de archivo, pero se lee siempre con el lector secuencial de la biblioteca (`RarReader`), que
se guarda donde quedó. Es el único camino que verifica el contenido (punto 3).

- **Sólido:** leer en el orden del archivo decodifica una vez.
- **No sólido:** el lector salta las entradas anteriores sin decodificarlas, moviéndose en el origen.
- Leer hacia atrás empieza de nuevo.
- Se comprueba que la entrada a la que llega el lector es la del listado.
- **Una entrada que se deja a medias** (F3 cerrado antes del final) cancela el lector y lo suelta. Seguir de largo
  obligaría a decodificar el resto sin poder cancelarlo. La lectura siguiente empieza de nuevo.

**Lo que se toma del archivo:**

- **Fechas:** se pasan a UTC según su `Kind`. 7z da hora local; RAR da DOS (sin zona), Unix (UTC) o `FILETIME`.
- **Modo Unix en 7z:** viene en la mitad alta de los atributos cuando está la marca `0x8000`, y de ahí salen los enlaces
  simbólicos. Hay que leer `ExtendedAttrib`: `Attrib` llega con esa mitad recortada.
- **Entradas:**
  - Las entradas anti de 7z (borrados de una actualización) no se listan.
  - Los nombres repetidos se quedan con el primero, como en zip.
- **Cifrado:**
  - Una entrada cifrada se lista; al abrirla da `Unreadable(Encrypted)`.
  - Un RAR o un 7z con los nombres cifrados no se puede listar, y lo dice (`Encrypted`).
  - La biblioteca marca como cifrados en 7z los archivos sin bloque (los vacíos); se corrige, porque no tienen nada que
    descifrar.
- **Volúmenes:** un volumen de un RAR de varios es `Unsupported`.

### 6. Empaquetar en tar.bz2

`TarPacker` y `TarArchiveWriter` reciben una función de compresión en vez de `bool gzip`. Hay cuatro empaquetadores:
zip, tar, tar.gz y tar.bz2.

El compresor bzip2 de SharpCompress escribe síncrono y byte a byte. `Bzip2Output` le hace escribir en memoria, en trozos
de 64 KB, y vacía lo producido al archivo de forma asíncrona después de cada trozo:

- Entre trozos ve la cancelación.
- Un bloque bzip2 son 900 KB de entrada: hasta llenarlo no se escribe nada al archivo.
- Al cerrar, `Finish()` comprime el último bloque. `Dispose` cerraría también la memoria antes de vaciarla.

### Rendimiento

Medido en un Mac arm64 (Release) con 10 MB de texto (páginas de manual y diccionario):

| | SharpCompress | Herramienta del sistema |
|---|---|---|
| bzip2, comprimir | 13 MB/s | `bzip2`: 24 MB/s |
| bzip2, descomprimir | 33–40 MB/s | `bzip2 -d`: 66 MB/s |
| xz, descomprimir | 67–92 MB/s | `xz -d`: 136 MB/s |

Más o menos la mitad que el código nativo, aceptable para un formato que se lee de vez en cuando. El primer número de
cada rango es la primera corrida, antes de que el JIT optimice.

Con la app publicada, Enter sobre un 7z sólido de 60 KB se dibuja en 55 ms la primera vez y en 8 ms la siguiente
(`TEKIUM_TRACE_ARCHIVE`).

## Alternativas descartadas

- **Llamar a SharpCompress desde el pool:** con un origen remoto bloquea un hilo del pool por cada lectura de red.
- **Acceso directo en RAR:** no verifica el contenido, y en un RAR5 sólido da bytes equivocados sin aviso.
- **Decodificar el 7z a un temporal:** deja datos del usuario en disco, como se descartó en el ADR 0042.
- **`System.Formats.Tar` para leer el tar dentro del bzip2:** el lector de tar propio ya indexa y salta sin copiar. Solo
  cambia el decodificador.
- **Escribir 7z:** SharpCompress 1.0 no lo escribe.
- **Escribir xz:** SharpCompress tampoco lo escribe.

## Pruebas

**Archivos de prueba** (`tests/Tekium.Commander.Plugin.Archives.Tests/Fixtures`, con `NOTICE.md`):

- Los `7Zip.*.7z` y `Rar*.rar` vienen de las pruebas de SharpCompress (MIT).
- Hechos para estas pruebas:
  - `made.7z`: 7-Zip en Alpine, con enlace simbólico, archivo vacío y permisos;
  - `many.7z`: 20 archivos en un bloque;
  - `hidden.7z`: con los nombres cifrados;
  - `sample.tar.xz`;
  - `concatenated.tar.bz2`: dos flujos.

**`LibraryArchivesTests`:**

- Cada archivo de referencia lee bien su tamaño y CRC, en orden, hacia atrás y otra vez en orden:
  - 7z sólido y no sólido, PPMd y BCJ2;
  - RAR4 y RAR5, sólidos y no sólidos.
- Un archivo leído a medias no estropea el siguiente.
- Cifrado:
  - una entrada cifrada se lista y dice `Encrypted` al abrirla, en 7z y RAR5;
  - un RAR y un 7z con nombres cifrados dicen `Encrypted` al listarlos.
- Un volumen de un RAR de varios es `Unsupported`.
- El 7z hecho en Linux conserva el archivo vacío, el enlace (listado como enlace, no se sigue), los modos y la fecha.
- Leer los 20 archivos de un bloque sólido en orden lee del origen como mucho el tamaño del archivo (más 192 KB de
  búfer), no diez veces. Leer hacia atrás sigue dando bytes correctos.
- Daño en 48 variantes de cinco archivos (40 bytes alterados repartidos y 8 truncados):
  - el resultado es siempre `Unreadable` o una lectura con el CRC correcto;
  - nunca una excepción, un cuelgue (límite de 20 s) ni bytes equivocados.

**`CompressedTarTests`:**

- tar.xz se lee como un tar, y dañado es `Damaged`.
- Un bzip2 de dos flujos se lee entero.

**`PackerTests`, con tar.bz2 agregado a todas:**

- Ida y vuelta con el lector del plugin y con `BZip2Stream` + `TarReader`.
- `tar -xf` y `bzip2 -t` lo aceptan.
- Un tamaño distinto del declarado falla su paso.
- Una escritura que falla no escribe más.
- Un byte dañado en la cabecera, en el primer bloque o en el CRC final, y un archivo truncado: ilegible.
- Leer las 40 entradas en orden decodifica una vez.

**Motor (`PackTests`):**

- Alt+F9 y Alt+Shift+F9 sobre un 7z y dos RAR sólidos (RAR4 y RAR5): todo sale entero, y la prueba pasa limpia.
- tar.bz2 en empaquetar y desempaquetar, en probar un archivo sano y en probar uno dañado.

Medido con un contador temporal (no queda en el código):

- Desempaquetar o probar `many.7z` decodifica su bloque una sola vez.
- En `7Zip.solid.7z` el motor va en otro orden que el archivo (4, 2, 3), pero cada bloque se decodifica una vez.
- En los RAR sólidos de prueba, el orden del motor coincide con el del archivo.

**`ArchivesModuleTests`:** los siete esquemas, los once sufijos y los cuatro empaquetadores. Un esquema tomado por otro
módulo no reclama sus sufijos.

**Plugin cargado (`ArchivesPluginTests`):**

- Empaquetar y leer un tar.bz2.
- Leer un 7z y un RAR5 sólidos, dejando una lectura a medias.

En los dos casos, el contexto del plugin se recolecta al descargarlo.

## Consecuencias

- `SharpCompress.dll` (1,5 MB) va en `plugins/archives/`, y su licencia en `licenses/SharpCompress-MIT.txt`. Los
  scripts de empaquetado comprueban los dos.
- **F3 o copiar una de las últimas entradas de un 7z o RAR sólido** decodifica todo lo anterior del bloque, igual que
  7-Zip y WinRAR.
- **Desempaquetar recorre carpeta por carpeta.** Si ese orden no coincide con el del archivo sólido, el RAR vuelve a
  empezar cada vez que el recorrido salta hacia atrás. En 7z pasa lo mismo, pero dentro de un bloque. Ordenar el
  recorrido por posición en el archivo queda pendiente; para eso el plugin tendría que exponer esa posición.
- **Listar un `.tar.bz2` o `.tar.xz`** lo decodifica entero, como `.tar.gz` (ADR 0042). bzip2 es el más lento de los
  tres.
- **Sin contraseñas.** Lo cifrado se lista y dice que está cifrado. Pedir la contraseña necesita un contrato y una
  interfaz que no existen.
- Los RAR de varios volúmenes no se leen.
- Los enlaces simbólicos de RAR se listan como archivos. Los de 7z sí se reconocen.
- `.bz2` y `.xz` sueltos (sin tar) no se abren todavía.
- No se escribe 7z ni xz.
- Cada archivo abierto con la biblioteca tiene su hilo, y cada hilo reserva su pila. Con cuatro sesiones guardadas por
  proveedor, son pocos.
