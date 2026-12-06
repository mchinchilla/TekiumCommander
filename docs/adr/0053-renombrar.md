# 0053 — Renombrar con Shift+F6 y F2

**Estado:** aceptada · 2026-12-06 · M6

## Contexto

No había forma de renombrar una entrada. F6 mueve al otro panel y, a diferencia de Total Commander, no deja escribir
un nombre nuevo. El usuario pidió renombrar la entrada seleccionada, con un atajo.

## Decisión

### 1. La tecla y qué se renombra

- **Shift+F6**, la tecla de Total Commander para renombrar en el mismo panel. Estaba libre y sigue la lógica de F6:
  mover, pero dentro de la misma carpeta.
- **F2 hace lo mismo.** Es la tecla de renombrar del Explorador de Windows y de los gestores de archivos de Linux
  (Nautilus, Dolphin), y también estaba libre. Total Commander la usa para volver a leer la carpeta; aquí eso es
  Ctrl/⌘+R (ADR 0033), así que no hay conflicto. En el Finder renombrar es Enter, que aquí abre.
- **La entrada bajo el cursor**, archivo o carpeta. **Las marcas no cuentan y se conservan**: renombrar varias a la vez
  es otra herramienta (renombrado múltiple) y queda fuera.
- Sobre `..` no hace nada. Dentro de un archivo comprimido se rechaza como cualquier escritura (ADR 0017).
- **Como las demás teclas de archivos**, no actúa mientras se escribe en la barra de ruta, en Filtrar o en un diálogo.
- **Botón en la barra** (agregado a pedido del usuario), entre Mover y Nueva carpeta, con el título del diálogo como
  etiqueta y Shift+F6 en el tooltip. Es el bit `Rename` de `ToolbarButtons` (`"rename"` en `settings.json`); la lista
  `offered` del ADR 0044 lo muestra también a quien ya tenía la barra configurada. El ícono es un campo de texto con
  el cursor de escritura.

### 2. El diálogo

- **Es el diálogo de siempre, con el nombre actual escrito.** Para un archivo, solo la raíz queda seleccionada: en
  `notes.txt`, `notes`. Así lo que se escribe conserva `.txt`, como en el Finder y en Total Commander.
  - Se selecciona entero el nombre de una carpeta, uno sin punto y uno que empieza con su único punto (`.bashrc`).
  - La regla está en `Core` (`EntryNames.StemLength`), con pruebas primero; la ventana solo la aplica.
- **El nombre se toma tal como se escribió, sin recortar.** Un espacio agregado a propósito es otro nombre, y un
  cambio solo de mayúsculas (`readme.md` → `README.md`) es un renombrado.
- **Enter con el nombre sin cambios no hace nada**, ni siquiera encola una operación.
- **Un nombre inválido se vuelve a preguntar**, con el motivo bajo el campo, como el destino de F5 y F6.
  - Inválido es: vacío, `.`, `..`, con `/` o NUL;
  - en un disco de Windows, además, con `<>:"/\|?*` o caracteres de control, o **terminado en punto o en espacio**:
    Windows los quita de la ruta, así que `x` → `x.` se renombraría a sí mismo y diría que lo hizo.
  - La regla pasa a `Core` (`EntryNames.IsValid`) y la usa también F7.

### 3. La operación

- **`RenameRequest(Source, Target)` en la cola**, como las demás operaciones. Por la cola se registra en el historial,
  así que **Ctrl+Z lo deshace**; y un renombrado detrás de una copia larga espera su turno, en orden.
- **Un solo `RenameAsync` sin reemplazar.** Un nombre ocupado se rechaza y se informa («Something else already has that
  name»); nunca se pisa nada.
- **Nunca se convierte en copiar y borrar.** Si el proveedor responde `CrossDevice` (el de SFTP puede hacerlo ante un
  fallo genérico), es un error. Un `MoveRequest` no sirve aquí: trata un cambio solo de mayúsculas como la misma
  entrada y lo saltaría.
- **Se deshace como un movimiento** (`UndoMove`), con el mismo rename sin reemplazar.
- **El cursor sigue a la entrada** con su nombre nuevo, salvo que el usuario lo haya movido mientras la operación
  esperaba en la cola.
- **El otro panel la sigue:** si estaba dentro de la carpeta renombrada, o dentro de un archivo comprimido que estaba en
  ella o era la entrada renombrada, se abre en el mismo lugar bajo el nombre nuevo (`VfsPaths.Rebase`, en `Core`).

### 4. Cambiar solo mayúsculas

En un disco que no distingue mayúsculas, el nombre nuevo «ya existe»: es la misma entrada. Se verificó en cada
proveedor, comparando el listado de forma ordinal, porque leer `CASE.txt` funciona aunque el nombre no haya cambiado:

- **macOS (APFS):** `renamex_np` con `RENAME_EXCL` renombra; una entrada *distinta* que difiere en mayúsculas sigue
  dando `EEXIST`. La prueba del contrato corre contra el disco real.
- **Memoria:** sin distinguir mayúsculas, renombra y se deshace (`RenameTests`); el contrato corre además sobre uno
  que sí distingue.
- **SFTP**, contra el servidor OpenSSH de las pruebas: renombra.
- **Windows:** `MoveFileEx` sin reemplazar debería renombrar; no se verificó en Windows.

## Lo que no hace

- **En FAT y exFAT, cambiar solo mayúsculas falla** con «ya existe». Esos volúmenes no tienen rename atómico sin
  reemplazar, y el camino alternativo (`link`, `O_EXCL`, `mkdir`) choca con la entrada misma. Lo mismo puede pasar con
  un servidor SFTP sobre un disco que no distingue mayúsculas. Arreglarlo exige dos renames por un nombre temporal en el
  proveedor, con vuelta atrás; queda pendiente.
- **Las pestañas en segundo plano no se actualizan.** Una pestaña dentro de la carpeta renombrada dice que la carpeta
  no existe al mostrarla. Mover con F6 ya hace lo mismo.
- **Una marca sobre la entrada renombrada se pierde:** las marcas se guardan por nombre.
- **Un archivo abierto en un visor**, en Unix, se renombra y el visor sigue con la ruta vieja; en Windows el sistema
  lo impide y se informa como bloqueado.

## Consecuencias

- Sin cambio de contrato: `RenameAsync` ya era parte de `IWritableFileSystemProvider`.
- F7 rechaza ahora, en Windows, un nombre terminado en punto o espacio.
- Pruebas:
  - Core: nombres y raíz seleccionada (`EntryNamesTests`) y `Rebase` (3);
  - motor: renombrar, deshacer, nombre ocupado, solo mayúsculas, `CrossDevice`, rechazo, cancelado y solo lectura (8);
  - contrato de proveedores: solo mayúsculas en disco local, memoria y SFTP (3);
  - app: el modelo de vista (8), Shift+F6 en la ventana real con el diálogo y su captura (1), y Shift+F6 y F2 junto a
    las demás teclas de operaciones, que no actúan mientras se escribe en un campo (1).
