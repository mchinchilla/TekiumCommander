# 0016 — Contrato 0.4: archivos comprimidos como carpetas

**Estado:** aceptada · 2026-12-02 · segundo paso de M4

## Contexto

M4 abre un `.zip` (luego `.tar`) como si fuera una carpeta, desde un plugin. Para eso el contrato necesita: una ruta
que diga *dentro de qué archivo* está, una forma de saber qué nombres se abren como archivo comprimido sin ejecutar
código de plugin al navegar, un camino para que el plugin lea el archivo donde sea que esté, lectura en cualquier
posición (el directorio central de un zip está al final) y un resultado para contenido dañado o cifrado.

## Decisión

- **Ruta con contenedor.** `VfsPath` gana `Container` (`VfsContainer`, una clase con la ruta completa del archivo
  comprimido, que puede a su vez estar dentro de otro). `VfsPath.Inside(archivo, esquema)` es la raíz. Moverse dentro
  (`with { Path = ... }`, `VfsPaths.Child`) conserva el contenedor; el padre de la raíz es la carpeta del archivo, con
  el cursor sobre él. El contenido de un archivo está "debajo" de cada carpeta que contiene al archivo
  (`IsSameOrUnder`). La igualdad es exacta (ordinal): `A.zip` y `a.zip` son contenedores distintos; como los archivos
  comprimidos son de solo lectura, no hay "copiar dentro de sí mismo" que proteger.
- **Cómo se muestra.** `VfsPaths.Display` da la ruta del archivo seguida de la interior (`/home/u/a.zip/docs`), en la
  barra de ruta, el progreso y los informes. Lo que se escribe en la barra se interpreta con `VfsPaths.FromTyped`:
  dentro del archivo más interno cuya ruta sea prefijo, o en el sistema de archivos que contiene al más externo.
  - **En Windows, con el separador del disco** (2026-12-03). Si el archivo más externo está en el disco local, la parte
    interior también se muestra con `\`: `C:\u\a.zip\docs`, no `C:\u\a.zip/docs`.
    - Al escribirla se acepta cualquiera de los dos separadores, y el nombre del archivo no distingue mayúsculas, como
      los nombres de Windows. Por dentro la ruta sigue con `/`.
    - Un archivo en otro sistema (`sftp://…/a.zip/docs`) conserva las `/` de su dirección.
    - En macOS y Linux nada cambia: ahí `\` es parte de un nombre.
    - `Display` y `FromTyped` reciben las reglas como parámetro (`windows:`), así que se prueban en cualquier sistema
      (`ArchiveSeparatorsTests`).
- **`Unreadable(Path, Reason)`**, con `Damaged`, `Encrypted`, `Unsupported`: caso nuevo en las unions de listar, stat,
  abrir, leer y copiar, y en el `ItemError` del motor. No es un error de E/S: reintentar no ayuda. El panel y el informe
  tienen un mensaje por motivo.
- **Formatos por sufijo, solo datos.** `IModuleRegistry.AddArchiveFormat(new(".zip", "zip"))`. El host compara nombres
  él mismo: el sufijo más largo gana (`.tar.gz` antes que `.gz`), sin distinguir mayúsculas, y debe quedar un nombre
  antes. Ningún código de plugin corre al navegar carpetas normales. Choque de sufijos: `SuffixTaken`, gana el primero.
  Descargar el módulo quita sus formatos.
- **Búsqueda de proveedores.** `IModuleRegistry.FileSystems` (`IFileSystemLookup`) deja al plugin leer el archivo
  contenedor con el proveedor que corresponda. **Regla:** se resuelve en cada uso y no se guarda nada que devuelva más
  allá de una llamada; un proveedor guardado ancla al módulo dueño y no se podría descargar. Simétricamente, el host no
  guarda nada con tipo de plugin: el índice de un archivo vive dentro de la instancia del proveedor del plugin.
- **Lectura con acceso aleatorio, opcional.** `IRandomAccessReadHandle : IReadHandle` con `Length` y
  `ReadAtAsync(offset, ...)`, sin estado: varios lectores comparten un manejador desde hilos distintos. El adaptador
  local lo implementa (`pread` en Unix, `ReadFile` con desplazamiento en Windows, donde la posición secuencial la lleva
  el propio manejador). Si el contenedor no lo ofrece (un archivo dentro de una entrada comprimida), el plugin responde
  `Unreadable(Unsupported)` en M4; no se vuelca a disco en silencio.
- Contrato **0.4**: hay casos nuevos en unions públicas, así que un plugin 0.3 no carga.

## Consecuencias

- `VfsPath` creció un campo de referencia. Medido después del cambio, en el mismo estado de vnodes que la línea base:
  ver PLAN §4.
- Un archivo comprimido anidado (zip dentro de zip) se lista solo si el proveedor exterior entrega acceso aleatorio;
  con zip no lo hace (deflate es secuencial). Límite conocido de M4.
- La barra de ruta no distingue un archivo real `a.zip/x` de la carpeta `x` dentro de `a.zip`: gana el archivo
  comprimido cuando se está dentro de él.
