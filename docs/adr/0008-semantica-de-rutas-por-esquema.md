# 0008 — Semántica de rutas por esquema

**Estado:** aceptada · 2026-12-02

## Contexto
M2 necesita subir al padre (Backspace, fila `..`), entrar a un hijo y dejar el cursor en la carpeta de la que se salió.
`VfsPath` es un par `(Scheme, Path)` y hasta ahora nada decía cómo se parte una ruta. Las reglas del disco local no son
las de un ZIP o un SFTP: Windows tiene unidades (`C:\`) y recursos UNC (`\\servidor\recurso\`), y los esquemas virtuales
no.

## Decisión
`Core.Paths.VfsPaths` (puro, sin I/O, con TDD) hace la aritmética de rutas:

- **`file`**: las reglas del SO anfitrión, vía `Path.GetDirectoryName`/`Path.Join`. La raíz (`/`, `C:\`,
  `\\servidor\recurso\`) no tiene padre.
- **Cualquier otro esquema**: rutas absolutas separadas por `/` con raíz `/`, iguales en todos los SO. Los plugins
  (M4, M5) reciben y devuelven rutas en esa forma.
- `TryGetParent` devuelve además el nombre del hijo, que el panel usa para dejar el cursor sobre la carpeta de la que
  salió.
- La barra de ruta navega dentro del esquema actual: lo que se escribe es la parte `Path`. Un esquema escrito a mano
  (`sftp://…`) se decidirá con el primer plugin remoto, M5. **Decidido en ADR 0022:** `esquema://[usuario@]host[:puerto]/ruta`
  lleva a otro sistema de archivos y `file://` al disco local; una ruta sin esquema sigue siendo del sistema actual.

## Consecuencias
- Los tests de rutas de Windows se omiten en macOS y Linux. Por eso la suite reporta 3 omitidos; se verifican cuando
  corra en Windows.
- Ningún código fuera de `VfsPaths` parte rutas a mano.
