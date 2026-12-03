# 0031 — Linux con Velopack: AppImage armado en un contenedor

**Estado:** aceptada · 2026-12-03 · M6

## Contexto

El ADR 0025 §5 pedía AppImage y `.deb` para `arm64` y `x64`. Después de Windows (ADR 0030), el usuario pidió **seguir con
Linux usando Velopack**. `vpk` arma en Linux un AppImage y nada más: no hace `.deb`.

Velopack ya es dependencia de `Host` (revisada en el ADR 0030). Este paso no agrega ninguna dependencia nueva.

## Decisión

### Formato

- **Solo AppImage**, para `x64` y `arm64`.
- **El `.deb` queda fuera por ahora.** Velopack no lo arma, y un `.deb` instala archivos de root que un actualizador por
  usuario no puede reemplazar. Si se pide, se arma aparte (con `dpkg-deb` en el mismo contenedor) y se decide cómo
  convive con las actualizaciones de Velopack.

### Identidad (la misma del ADR 0030)

| Campo | Valor | Por qué |
|---|---|---|
| `--packId` | `TekiumCommander` | Durable: de él dependen las actualizaciones |
| `--packTitle` | `TekiumCommander` | Marca (invariante 8): es el `Name=` del `.desktop` |
| `--packAuthors` | `Tekium` | El mismo editor que en Windows y macOS |
| `--channel` | `linux-x64`, `linux-arm64` | Un feed por arquitectura |
| `--icon` | `assets/icons/png/icon-512.png` | El PNG del ADR 0025 §1, sin rasterizar nada |
| `--categories` | `System;FileTools;FileManager` | Las del menú freedesktop para un gestor de archivos |

### Por qué en un contenedor

- **`vpk` necesita `mksquashfs` para armar el AppImage, y macOS no lo trae.** En lugar de pedir un `brew install`, se
  arma en una imagen propia, `tekium-linux-pack:<versión de vpk>` (`packaging/linux/Dockerfile`):
  - parte del SDK 10, porque `vpk` 1.2.161 apunta a `net10.0` y el SDK 11 no trae ese runtime;
  - instala `squashfs-tools` y `vpk` en `/opt/vpk`, con la versión de `dotnet-tools.json`;
  - corre desde `/tmp`, porque el `global.json` del repositorio exige el SDK 11.
- **La app se publica en el anfitrión**, con el mismo `dotnet publish` (composite R2R, D7) que Windows y macOS. El
  contenedor solo empaqueta.
- Los contenedores llevan nombre `tekium-linux-*` y `--rm`: no tocan nada más de Docker.

### Dónde queda cada cosa

- **El AppImage es de solo lectura** (ADR 0025 §2): la app no escribe junto a sí misma.
- **Los datos del usuario van en `$XDG_DATA_HOME/TekiumCommander`** (`~/.local/share` por defecto), como hasta ahora.
- La salida completa de Velopack (paquete `.nupkg` y `releases.linux-<arq>.json`) queda en
  `artifacts/linux/<arq>/releases`, para cuando haya actualizaciones.

### Scripts

- **`packaging/linux/build.sh [x64|arm64]`:**
  1. publica para `linux-<arq>`;
  2. comprueba `lang/`, `plugins/` y `licenses/`;
  3. ejecuta `vpk pack` en el contenedor;
  4. copia el resultado a `artifacts/packages/TekiumCommander-<versión>-linux-<arq>.AppImage`.
- **`packaging/linux/verify.sh [x64|arm64]`:**
  - **Contenido, en cualquier arquitectura:** abre el squashfs sin ejecutar el AppImage y revisa el `.desktop`, el
    ícono, `lang/`, `plugins/` y `licenses/`.
  - **Ejecución, solo en la arquitectura nativa de Docker:** Debian bookworm-slim con lo mínimo de un escritorio (Xvfb,
    fontconfig, ICU), `HOME` falso y el AppImage montado de solo lectura. Arranca con `TEKIUM_EXIT_AFTER_FIRST_RENDER`
    en inglés y en español, carga los plugins y entra a un `.zip`. Falla si la app escribe en la carpeta de datos.

## Verificación

| Arquitectura | Tamaño | Contenido | Ejecutado |
|---|---:|---|---|
| arm64 | 70 MB | ✔ | ✔ en contenedor (Docker en Apple silicon) |
| x64 | 74 MB | ✔ | ✘: Docker aquí es arm64 y no emula x64 ("Exec format error") |

En el contenedor `arm64`, recién creado:

- `en_US`: primer cuadro en 220 ms; 2 plugins cargados en 12,8 ms; entrar al `.zip` en 45,8 ms.
- `es_ES`: primer cuadro en 200 ms, con el catálogo `es-ES`.
- La carpeta de datos quedó vacía.

El `.desktop` que genera Velopack: `Name=TekiumCommander`, `Exec=TekiumCommander`, `Icon=TekiumCommander`,
`Categories=System;FileTools;FileManager;`.

## Sin verificar

- **`x64` no se ejecutó.** Solo se comprobó su contenido.
- **Integración con el escritorio:** un AppImage no se instala. El menú y el ícono del lanzador dependen de que el
  usuario lo integre (AppImageLauncher, `gearlever`) o de que Velopack lo haga al actualizar. No se probó en un
  escritorio real.
- **El ícono de la ventana al ejecutar.** X11 lo toma de la ventana, no del `.desktop`, y no hay `Window.Icon`. Como en
  Windows, se agrega tras verlo.
- **Sin firma.** Los AppImage no se firman por costumbre; si se firma, será con `--signTemplate` o GPG cuando haya feed.
- **Wayland nativo:** Avalonia usa X11 (XWayland en un escritorio Wayland).

## Alternativas descartadas

- **`brew install squashfs` en el Mac del desarrollador:** cambia la máquina de quien empaqueta. El contenedor deja todo
  fijado en el repositorio.
- **`appimagetool` a mano y `dpkg-deb`, como pedía el ADR 0025 §5:** más piezas propias, y ninguna deja el camino de las
  actualizaciones que ya abrió el ADR 0030.
- **Emular `x64` con QEMU para ejecutarlo:** el Docker de esta máquina no lo trae configurado, y una emulación lenta no
  diría nada útil sobre el arranque. Se deja para una máquina o CI `x64`.

## Siguientes pasos (no hechos)

- Actualizaciones (las mismas del ADR 0030): feed, `UpdateManager`, medir `Run()` en cada arranque.
- Ejecutar `x64` en una máquina `x64`.
- Decidir el `.deb`.
