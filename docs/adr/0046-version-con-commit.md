# 0046 — La versión crece con cada commit y dice de cuál sale

**Estado:** aceptada · 2026-12-04 · M6

## Contexto

La versión (`0.5.0`) solo cambiaba si alguien la editaba en el csproj, y nadie lo hacía. Dos paquetes hechos en días
distintos no se distinguían, ni por el nombre del archivo ni dentro de la app. Velopack tampoco podía ofrecer uno como
actualización del otro, porque compara versiones. El usuario pidió ver los primeros 6 dígitos del commit y que la
versión suba.

## Decisión

### El número

- **`Major.Minor` se sube a mano** en `<TekiumRelease>` (`Tekium.Commander.Host.csproj`), al cerrar un hito: `0.5`
  ahora, `0.6` en M7.
- **El tercer número es la cantidad de commits** (`git rev-list --count HEAD`). En `main` solo crece, así que cada
  commit es una versión mayor que la anterior, sin que nadie tenga que acordarse: el commit 87 es `0.5.87`. Al subir
  `Minor` el conteo no vuelve a cero (`0.6.120`). No importa, porque sigue creciendo.
- **El hash no va en el número.** Un hash no tiene orden: como sufijo de prerelease, `0.5.87-a1b2c3` y `0.5.87-0f9e8d`
  se ordenarían por el hash, no por fecha.
- **Lo calcula un solo lugar por camino:**
  - `packaging/version.sh` para los tres empaquetados (Windows, macOS, Linux) y `verify.sh`. Rechaza un clon
    superficial, que contaría mal.
  - El target `TekiumCommitCount` para `dotnet build` y `dotnet run`. Sin git (un tarball de fuentes) queda
    `TekiumRelease.0`.
  - `TEKIUM_VERSION` sigue reemplazándolo para probar una actualización (ADR 0032).

### El commit

- **Va como metadato de build de SemVer**: `0.5.87+32ff5f`. SemVer lo excluye de toda comparación.
  - El SDK ya ponía los 40 dígitos en la versión informativa. El target `TekiumShortRevision` los deja en 6.
  - `-p:TekiumRevision` los reemplaza. Lo usa el empaquetado de Windows, que sabe si el árbol tenía cambios sin
    commit: entonces el valor es `32ff5f-dirty`. Un paquete `-dirty` no sale de ningún commit tal cual, y su número es
    el del commit anterior.
- **Dónde se ve:**
  - En la versión de producto del `.exe` (Propiedades → Detalles en Windows).
  - Al pie de Configuración, como «Versión 0.5.87 (32ff5f)». El texto sale del catálogo (`settings.version`); el número
    no se traduce. La app lo lee del runtimeconfig (`Tekium.Version`) con `AppContext.GetData`, sin reflection, como
    la dirección de actualizaciones (ADR 0032).
  - En el nombre de los paquetes de Windows: `TekiumCommander-0.5.87-32ff5f-windows-x64-setup.exe`.
- **En `artifacts/packages` queda solo el último paquete de Windows por arquitectura.** El script borra los anteriores
  antes de copiar los nuevos, porque uno viejo al lado es fácil de entregar por error. Las releases de Velopack
  (`artifacts/windows/<arq>/releases`) sí se acumulan, porque de ellas salen los deltas y el feed.

## Consecuencias

- Un commit que no se empaqueta igual consume un número: entre dos paquetes puede haber saltos (`0.5.87` → `0.5.93`).
- Reescribir la historia de `main` (rebase, squash) puede bajar el conteo, y una copia instalada no tomaría la versión
  más baja como actualización. `main` no se reescribe.
- La CI clona con profundidad 1: sus builds dicen `0.5.1`. No empaqueta, así que no importa; si algún día empaqueta,
  necesita `fetch-depth: 0` (`version.sh` falla a propósito si no).
- Por ahora el hash en el nombre y el borrado de paquetes viejos solo están en `packaging/windows/build.sh`. macOS y
  Linux nombran con la versión nueva, sin commit. El binario sí lo lleva en las tres plataformas, porque se construye
  con el mismo csproj.
- `dotnet run` muestra el commit de `HEAD` sin `-dirty`: en desarrollo el árbol casi siempre tiene cambios, y marcarlo
  costaría otra llamada a git en cada build.
