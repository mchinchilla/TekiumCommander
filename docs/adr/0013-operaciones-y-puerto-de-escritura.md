# 0013 — Operaciones: puerto de escritura, motor y deshacer

**Estado:** aceptada · 2026-12-02 · M3

## Contexto
M3 agrega copiar, mover, borrar y crear carpeta, con conflictos, progreso, cancelación y deshacer. El criterio de
hecho es una copia masiva con conflictos que no pierde ningún archivo. El puerto tiene que servir también a los plugins
de M4 (ZIP, solo lectura al principio) y M5 (SFTP, copia entre proveedores), y por ADR 0007 un caso nuevo en una union
pública rompe a los plugins: los casos se enumeran ahora pensando en esos proveedores.

## Decisión

### Puerto (contrato 0.3)
- `IFileSystemProvider` suma `StatAsync` y `OpenReadAsync`: todo proveedor puede describir una entrada y dejar leer un
  archivo, porque así sale una copia de él.
- La escritura va en una interfaz **opcional**, `IWritableFileSystemProvider`: `CreateFileAsync`,
  `CreateDirectoryAsync`, `RenameAsync`, `ResolveAsync`, `DeleteAsync` y `CopyFileAsync`. Un proveedor de solo lectura
  no implementa nada y la UI no ofrece escribir en él; ningún método lanza `NotSupportedException`.
- Implementar la interfaz **es** declarar la capacidad: se quitan `FileSystemCapabilities.Write` y `Rename`, que podían
  contradecirla. Quedan `Attributes` y `Links`, rasgos más finos que no tienen interfaz.
- `RenameMode.Replace` reemplaza un archivo, nunca una carpeta (`AlreadyExists`): `rename(2)` reemplazaría una carpeta
  vacía en silencio.
- `ResolveAsync` devuelve la ruta real, con todos los enlaces seguidos. El motor la necesita para el destino: copiar una
  carpeta a un enlace que apunta dentro de ella misma solo se detecta subiendo por los ancestros reales. Lo encontró la
  prueba sobre disco real; el modelo en memoria no tenía enlaces con destino. Un proveedor sin enlaces devuelve la ruta
  tal cual.
- Cada método cambia **una** entrada. Recursión, conflictos y deshacer son del motor.
- **El proveedor es la autoridad de los conflictos**, de forma atómica: `CreateFileAsync` nunca reemplaza (crear-nuevo),
  `RenameAsync` con `RenameMode.NoReplace` tampoco. Un `stat` previo es solo para preguntar antes de copiar; si otro
  proceso crea el archivo en el medio, el `AlreadyExists` final lo detecta igual.
- Los archivos se leen y escriben con `IReadHandle`/`IWriteHandle`, no con `Stream`: un disco lleno o un error a mitad
  de la copia es un caso de union (`NoSpace`, `Failed`), no una excepción (invariante 3). `CommitAsync` es obligatorio:
  aplica fecha y permisos del origen, y ahí aparecen los errores de escritura diferidos.
- `CopyFileAsync` tiene implementación por defecto (`StreamedCopy`, búfer de 1 MiB del pool), que es también el camino
  entre proveedores distintos. Un proveedor la reemplaza por algo más rápido (clonado, copia del servidor) con el mismo
  contrato: nunca reemplaza, aplica metadatos y no deja un destino parcial.
- `EntrySnapshot` describe una entrada sin depender de un listado. Lleva `EntryIdentity` (dispositivo e inodo, o
  volumen e índice en Windows): dos rutas con la misma identidad son el mismo archivo, así que sobrescribir una con la
  otra lo destruiría. Así se detecta aunque el camino sea un enlace o un nombre que solo cambia en mayúsculas.
- Casos nuevos pensando en ZIP y SFTP: `AlreadyExists`, `NotAFile`, `NotEmpty`, `CrossDevice`, `Locked`, `NoSpace`,
  `InvalidName`, `NoTrash`. Se reutilizan `NotFound`, `Denied`, `Failed` y `Cancelled` del listado.

### Motor (`Operations`)
- **Referencias:** `Operations` referencia `Abstractions` y `Core`, nada más (lo verifica `Architecture.Tests`).
  La política de conflictos y los nombres alternativos son código puro en `Core`, con TDD.
- **Cola** serial: una operación a la vez, cada una con su `CancellationToken`.
- **Reglas que el motor garantiza, cada una con su prueba:**
  1. Todo archivo se escribe a un temporal hermano y después se renombra al nombre final. Una cancelación, un fallo o
     un cierre abrupto nunca dejan un archivo truncado con el nombre real, ni tocan el destino que existía.
  2. Sobrescribir es renombrar el temporal encima del destino (`RenameMode.Replace`), atómico.
  3. Mover borra el origen solo después de que la copia quedó en su lugar. Dentro de un mismo volumen es un solo
     `RenameAsync`; con `CrossDevice` cae a copiar y borrar.
  4. Copiar algo sobre sí mismo (misma identidad) o una carpeta dentro de su propio subárbol se rechaza.
  5. Borrar nunca recorre un enlace: se borra el enlace, no su destino.
  6. El fallo de un elemento no detiene el lote: se registra y se sigue con el siguiente.
- **Conflictos:** el motor pregunta a la UI y la respuesta puede valer para todos (sobrescribir, sobrescribir si es
  más viejo, omitir, renombrar con nombre alternativo, cancelar). Carpeta sobre carpeta se fusiona; archivo sobre
  carpeta o carpeta sobre archivo no se sobrescribe nunca.
- **Progreso:** primero un recorrido que cuenta archivos y bytes; después la ejecución, que informa como máximo
  cada ~100 ms.

### Deshacer
- Cada operación terminada (o cancelada) deja un diario de pasos inversos: borrar lo que se creó (solo si sigue igual:
  mismo tamaño y fecha), quitar las carpetas creadas si quedaron vacías, renombrar de vuelta lo que se movió, restaurar
  de la papelera lo que se borró.
- Lo que no se puede deshacer queda en el diario como tal y el deshacer lo informa: **sobrescribir no se deshace**
  (decisión del usuario: sin respaldo del archivo reemplazado) y **el borrado definitivo tampoco**.
- **F8 envía a la papelera del SO** y se deshace; **Shift+F8 borra definitivamente**, con una confirmación más fuerte
  (decisión del usuario).
- Un volumen sin papelera (recurso de red, solo lectura, Windows por ahora) devuelve `NoTrash`: no se toca nada y la
  UI ofrece borrar definitivamente. No es `Denied` ni `Failed`, porque la respuesta correcta de la UI es otra.

### Papelera por SO
- **macOS:** `-[NSFileManager trashItemAtURL:resultingItemURL:error:]` por el runtime de Objective-C (`objc_msgSend`
  declarado con la firma exacta de cada método, sin reflection). Es la papelera de Finder: `~/.Trash` o
  `.Trashes/uid` del volumen, también en FAT. Errores leídos de este SO: 4 → `NotFound`, 513 → `Denied`,
  3328 (`NSFeatureUnsupportedError`, p. ej. solo lectura) → `NoTrash`. Restaurar renombra de vuelta sin reemplazar; no
  hace falta Acceso total al disco (listar `~/.Trash` sí lo pediría, mover una entrada conocida no). "Devolver" de Finder
  no conoce estas entradas: usa metadatos privados.
- **Linux:** spec de papelera de freedesktop.org 1.0, compartida con el gestor de archivos del escritorio. Mismo
  dispositivo que la papelera de casa (`$XDG_DATA_HOME/Trash`) → esa; otro → `$topdir/.Trash/$uid` si `.Trash` es una
  carpeta real con sticky bit, si no `$topdir/.Trash-$uid`. El `.trashinfo` (ruta codificada como URL, relativa al
  `topdir` fuera de casa) se crea primero con `O_EXCL` y reserva el nombre; después se renombra sin reemplazar. Nunca
  se copia entre dispositivos: sin papelera usable es `NoTrash`.
- **Windows: sin implementar.** `IFileOperation` necesita un sumidero de progreso COM solo para saber dónde quedó el
  elemento, y restaurar depende del formato `$I`/`$R` de la Papelera. Demasiado para escribir sin poder ejecutarlo:
  todo devuelve `NoTrash`. Decisión del usuario: queda para cuando haya una máquina o CI Windows donde ejecutarlo.
- Pruebas: la misma suite de contrato (carpeta entera y vuelta, restaurar nunca reemplaza) en memoria y en disco, y el
  motor (F8 y deshacer) sobre disco. En Linux la papelera de casa se redirige a la carpeta temporal; en macOS se usa la
  real y cada prueba devuelve lo que tomó.

### Adaptador local
- **P/Invoke en los tres SO** (decisión del usuario): `LibraryImport` sobre libc en macOS y Linux, y Win32 en Windows.
  Las API de archivos de .NET lanzan excepciones ante resultados esperados, y eso choca con la invariante 3. El código
  de Windows queda sin verificar hasta que corra la CI.
- `stat` sin seguir enlaces: `lstat` en macOS (`lstat$INODE64` en x64), `statx` en Linux, `CreateFileW` con
  `OPEN_REPARSE_POINT` en Windows. Offsets de estructuras y constantes leídos de los headers de cada SO, no de memoria.
- **Crear sin reemplazar:** `O_CREAT|O_EXCL` en macOS y Linux, `CREATE_NEW` en Windows; funciona en todo volumen
  probado, FAT y exFAT incluidos. `open` es variádica y en arm64 de Apple los argumentos variádicos van por la pila,
  mientras que una declaración de argumentos fijos pone el modo en un registro donde `open` no lo lee. La declaración
  de macOS arm64 rellena los registros x2–x7 con seis enteros para que el modo caiga en la pila; una prueba verifica que
  el archivo nace `0600`. (Un primer intento con `mkostemp` + `renamex_np` fallaba en FAT y exFAT: ver abajo.)
- **Renombrar sin reemplazar:** `renamex_np(RENAME_EXCL)` en macOS, `renameat2(RENAME_NOREPLACE)` en Linux, `MoveFileExW`
  sin `REPLACE_EXISTING` en Windows. Si el volumen no lo soporta, un archivo cae a `link` + `unlink` (también atómico) y
  una carpeta falla. **Nunca** se degrada a un rename que reemplaza.
- Fecha y permisos se aplican en `CommitAsync` (`futimens` + `fchmod`; `SetFileTime`) como mejor esfuerzo: FAT o exFAT
  rechazan permisos y el contenido es lo que importa. Los errores diferidos que aparecen al cerrar sí se informan.
- **Volúmenes sin renombrar-sin-reemplazar atómico (macOS con FAT o exFAT):** `renamex_np(RENAME_EXCL)` devuelve
  `ENOTSUP` y FAT no tiene enlaces duros. Decisión del usuario: **reservar el nombre**. Se crea vacío con creación
  atómica (`O_CREAT|O_EXCL`, o `mkdir` para una carpeta), que es lo que decide el conflicto, y después se renombra
  encima con `rename(2)`, que reemplaza un archivo vacío o una carpeta vacía (verificado en las dos). Nunca se reemplaza
  algo que ya existía. Precio: un corte entre los dos pasos deja una entrada vacía con el nombre real, nunca contenido
  parcial. Si el rename falla, la reserva se quita solo si sigue siendo la misma (identidad) y vacía. En volúmenes con
  enlaces se prueba antes `link` + `unlink`, que no deja nada. Linux soporta `RENAME_NOREPLACE` en vfat y exfat
  (probado en contenedor con imágenes reales) y no pasa por aquí. Prueba propia con `TEKIUM_NO_ATOMIC_RENAME_VOLUME`.
- AppleDouble: en FAT, macOS guarda los atributos extendidos en archivos `._nombre`. Empiezan con punto, así que el
  lector ya los marca ocultos y solo se ven con "Archivos ocultos", como en Finder. Al copiar una carpeta desde FAT
  viajan como archivos comunes: no se pierde nada. Convertirlos de vuelta en atributos extendidos sería una función
  nueva (copiar atributos extendidos), no una corrección; queda fuera de M3.
- Verificación: una misma suite de contrato corre contra el modelo en memoria y contra el disco real, y el motor corre
  sobre disco real (copia masiva con conflictos, enlaces, mover entre volúmenes y deshacer; el último necesita
  `TEKIUM_SECOND_VOLUME`). Pasa en macOS arm64 (APFS, entre APFS e imagen APFS) y Linux arm64 (contenedor del SDK 11,
  `/dev/shm` como segundo volumen). Sin ejecutar: Windows, macOS x64 (`lstat$INODE64`) y Linux x64 (la emulación de
  esta máquina no crea directorios).
- Primero el bucle portable de lectura y escritura, medido contra `cp`. Los caminos de clonado o copia en el kernel se
  agregan solo si no se llega al 85 % del presupuesto.

## Consecuencias
- Un proveedor de escritura implementa seis métodos simples y obtiene copia, conflictos y deshacer del motor.
- Cada archivo cuesta un rename extra (el temporal). Localmente es despreciable; en SFTP es una ida y vuelta más.
- Los enlaces simbólicos dentro de una copia se omiten y se informan hasta que exista una interfaz opcional de enlaces.
  Se omiten a la vista, nunca en silencio.
- `PLAN.md` §2 mostraba `CopyOutcome(Ok, Skipped, Conflict, ...)` en el contrato: `Conflict` y `Skipped` son conceptos
  del motor, no del proveedor, y viven en `Operations`.
