# 0025 — Empaque por sistema operativo

**Estado:** aceptada · 2026-12-02 · M6

## Contexto

M6 pide la app instalable en los tres sistemas: `.app` firmado, instalador o portable en Windows, AppImage y `.deb`, e
íconos por sistema. Decisiones del usuario al empezar:

- **macOS:** firma ad hoc por ahora. La firma Developer ID y la notarización vienen después.
- **Windows:** primero un `.zip` portable. El instalador se elige cuando haya una máquina Windows o una CI donde
  probarlo, porque en esta Mac no se puede ejecutar Windows.
- **Orden:** este ADR, después macOS, probado aquí.

Lo medido antes de escribir:

| RID | Archivos | Tamaño | `lang/` y `plugins/` |
|---|---:|---:|---|
| `osx-arm64` | 253 | 188 MB | sí |
| `osx-x64` | 253 | 170 MB | sí |
| `win-x64` | 255 | 272 MB | sí |
| `linux-arm64` | 253 | 182 MB | sí |

- Los cuatro se publican desde esta Mac, con el composite R2R de D7 y sin warnings.
- El binario de macOS con el `minos` más alto pide **macOS 14.0** (`vtool -show-build` sobre los 24 Mach-O).

## Decisión

### 1. Común

- **Se empaqueta la salida de `dotnet publish -c Release -r <rid>`**, nunca la de `build`: el composite R2R es el que
  se midió (D7).
- **Scripts en `packaging/<so>/`**, en bash, que se corren a mano. Nada en la CI todavía.
- **Salida en `artifacts/`**, ignorada por git: el bundle o árbol armado y el paquete final,
  `TekiumCommander-<versión>-<so>-<arquitectura>.<ext>`.
- **Versión:** `<Version>` en `Tekium.Commander.Host`, hoy `0.5.0` (M5 hecho). El resto de los ensamblados no la
  heredan: `Abstractions` fija la suya por el contrato (ADR 0015).
- **Íconos:**
  - `packaging/icons/render.sh` rasteriza `assets/icons/icon.svg` (PLAN §9) a PNG con AppKit
    (`packaging/icons/rasterize.swift`), que conserva la transparencia. Corre solo en macOS. Antes usaba QuickLook
    (`qlmanage`), que rellenaba de blanco las esquinas redondeadas: en Windows 11 oscuro se veía un cuadro blanco;
  - los PNG se guardan en `assets/icons/png/`, para que Linux y Windows se empaqueten sin un rasterizador;
  - todos los tamaños salen de `icon.svg`: el canal en `>` se sigue leyendo a 16 px. La variante de dos barras rectas
    que había para 16–32 px parecía un botón de pausa y se quitó;
  - macOS tiene su propia serie en `png/macos/`, con el dibujo en 824 de 1024 como pide la grilla de Apple. Sin ese
    margen, el ícono se ve más grande que los demás en el Dock.

### 2. La carpeta de instalación es de solo lectura

- **En los tres sistemas:**
  - un `.app` descargado corre trasladado (*translocation*) y sellado por su firma;
  - un AppImage es una imagen de solo lectura;
  - un `.deb` instala archivos de root.
- **Nada se escribe junto al ejecutable.** Ya se cumple: los módulos guardan bajo la carpeta de datos del usuario
  (`DataDirectory` en `Composition`). La configuración también: `<datos>/settings.json` (ADR 0028).
- **Lo que agrega el usuario va a una segunda ubicación por usuario.** Hoy un idioma se agrega soltando un `.po` junto
  al ejecutable, y los plugins se cargan desde `plugins/` ahí mismo. Dentro de un bundle firmado eso rompe el sello. Se
  leerán también de:
  - `<datos>/lang/`. Un catálogo del usuario **reemplaza** al incluido de su misma cultura: así se corrige una
    traducción sin reinstalar;
  - `<datos>/plugins/`. Un plugin del usuario con el mismo id que uno incluido **no se carga** y se informa: el código
    incluido y firmado no queda a la sombra de uno suelto.

  Es código nuevo, y va en su propio paso (orden, §6).

### 3. macOS

> **Reemplazado por el ADR 0034:** el bundle lo arma y lo firma ad hoc `vpk` (`packaging/macos/build.sh`), que agrega
> el actualizador y además produce un `.pkg`. Siguen valiendo el `Info.plist`, el ícono, un bundle por arquitectura, los
> permisos de la firma y lo dicho sobre Gatekeeper.

- **Bundle:**
  - `TekiumCommander.app/Contents/` con `Info.plist`, `MacOS/` (la salida de `publish` entera, con `lang/` y
    `plugins/`) y `Resources/TekiumCommander.icns`;
  - todo lo de `publish` queda en `MacOS/`, porque la app busca `lang/` y `plugins/` junto a `AppContext.BaseDirectory`
    y así no cambia código.
- **`Info.plist`:**
  - `CFBundleIdentifier` = **`com.tekium.commander`**. Es durable: los permisos de privacidad y las preferencias que
    concede macOS cuelgan de él;
  - `CFBundleName` y `CFBundleExecutable` = `TekiumCommander`, la marca (invariante 8);
  - la versión de §1, `LSMinimumSystemVersion` 14.0, `NSHighResolutionCapable` y `CFBundleIconFile`;
  - **sin textos de uso** (`NS…UsageDescription`). Serían literales visibles fuera del catálogo (invariante 8). Una app
    sin sandbox puede omitirlos, y macOS muestra entonces su propio texto, ya traducido, cuando la app entra a
    Documentos, Escritorio o Descargas.
- **Un bundle por arquitectura**, `arm64` y `x64`. Un binario universal no sirve: el composite R2R es IL más código
  nativo de una sola arquitectura, y `lipo` no lo puede fusionar.
- **Firma ad hoc** (`codesign -s -`), en este orden:
  1. cada archivo de `MacOS/` salvo el ejecutable principal. Los Mach-O se reconocen por contenido, no por extensión
     (`createdump` no tiene), y llevan *hardened runtime* y los permisos. Los demás (`.dll` de IL, `.json`, `.po`)
     llevan la firma en atributos extendidos. Sin eso, `codesign` rechaza el bundle: trata todo lo de `MacOS/` como
     código;
  2. el bundle, que firma el ejecutable principal.

  Se usa `--deep` solo para verificar.
- **Permisos de la firma:**
  - `com.apple.security.cs.allow-jit`: el runtime genera código. Probado: arranca con *hardened runtime*;
  - `com.apple.security.cs.disable-library-validation`: con firma ad hoc cada archivo cuenta como un equipo distinto,
    y sin este permiso `dlopen(libhostfxr.dylib)` falla ("different Team IDs"). Probado: sin él no arranca.

  Con Developer ID todos los archivos son del mismo equipo, y este segundo permiso debería sobrar. **No está
  verificado**: se confirma cuando llegue la firma real. Además, desde el paso 2 se cargan plugins de la carpeta del
  usuario, y uno que traiga una biblioteca nativa vendrá firmado por otro equipo. Para cargarla el permiso seguirá
  haciendo falta.
- **Paquete:** `ditto -c -k --keepParent` a un `.zip`. `zip` a secas pierde las firmas de los archivos que no son
  código, que viven en atributos extendidos. Un `.dmg` queda para cuando haya firma real.
- **En otra Mac,** Gatekeeper no abre un `.app` ad hoc descargado. La primera vez:
  1. abrirlo, aceptar el aviso;
  2. Ajustes del Sistema › Privacidad y seguridad › "Abrir igualmente".

  O bien `xattr -dr com.apple.quarantine TekiumCommander.app`.

  **Por eso M6 no queda cumplido en macOS con firma ad hoc.** Se cumple con Developer ID y notarización.

### 4. Windows

> **Reemplazado por el ADR 0030:** a pedido del usuario se usa Velopack, que arma desde macOS un instalador por usuario
> y el portable, con el ícono en el `.exe`. Lo de abajo queda como el plan original.

- **`.zip` portable** de `publish` para `win-x64` y `win-arm64`, armado desde macOS.
- **Ícono del `.exe`:** `ApplicationIcon` con un `.ico` hecho de los PNG de §1, en el paso de Windows.
- **Verificación:** solo por contenido (archivos, ícono, que `lang/` y `plugins/` estén). **No se ejecuta aquí.**
- El instalador (MSI o MSIX) se decide con una máquina Windows o una CI.

### 5. Linux

> **Reemplazado por el ADR 0031:** con Velopack, solo AppImage, armado en un contenedor. El `.deb` queda fuera por
> ahora. Lo de abajo queda como el plan original.

- **AppImage y `.deb`** para `arm64` y `x64`, con un `.desktop` y los íconos hicolor de los PNG de §1.
- Se arman con las herramientas de cada formato en un contenedor, como en M1 y M3.
- **Verificación:** `arm64` se instala y arranca en un contenedor con X virtual. `x64` se arma pero no se ejecuta
  aquí.

### 6. Orden (un commit por paso)

1. Este ADR, los íconos rasterizados y el `.app` de macOS.
2. Ubicación por usuario de catálogos y plugins (§2), test primero.
3. Windows: instalador y portable con Velopack (ADR 0030).
4. Linux: AppImage con Velopack (ADR 0031).

## Verificación del `.app`

Cada bundle se comprueba así, no solo lanzándolo desde Terminal:

- **Ida y vuelta:** descomprimir el `.zip` en otra carpeta, `codesign --verify --deep --strict`, y lanzarlo.
- **Solo lectura:** `chmod -R a-w` sobre el bundle, y correrlo con `TEKIUM_TRACE_ARCHIVE` y
  `TEKIUM_EXIT_AFTER_FIRST_RENDER`. Los plugins cargan y el catálogo `es` se encuentra.
- **Con `open`:** la carpeta de trabajo es `/` y el entorno es mínimo. Sin ruta, el panel abre la carpeta personal.
- **`x64`:** bajo Rosetta.
- **Ícono:** mirar las versiones de 16 y 32 px.

## Alternativas descartadas

- **Empaquetar con MSBuild** (targets en `Host`): mezclaría la herramienta de cada sistema (`codesign`, `iconutil`,
  `dpkg-deb`) con el build, y `dotnet build` dejaría de ser igual en los tres sistemas.
- **Recursos en `Contents/Resources/`:** es lo que Apple prefiere para lo que no es código, pero obliga a buscar
  `lang/` y `plugins/` en otro lugar solo en macOS. La firma de cada archivo resuelve lo mismo sin tocar código.
- **Binario universal:** ver §3.
- **Rasterizar en cada empaque:** necesita un rasterizador de SVG en cada sistema. AppKit existe solo en macOS, y
  agregar uno (librsvg, Svg.Skia) es una dependencia más para un archivo que cambia rara vez.

## Consecuencias

- `artifacts/` es la única salida del empaque, y está ignorada.
- La versión vive en un solo lugar (`Host`).
- Cambiar un SVG obliga a correr `render.sh` y a guardar los PNG en el mismo commit.
- La app instalada nunca escribe junto a su ejecutable. Lo que agrega el usuario vive en su carpeta de datos.

## Paso 1: hecho

- **Archivos:**
  - `packaging/icons/render.sh` y 18 PNG en `assets/icons/png/` (9 tamaños, y los mismos con margen en `macos/`);
  - `packaging/macos/build-app.sh [arm64|x64]`, con `Info.plist` y `entitlements.plist`;
  - la versión `0.5.0` en `Host`.
- **La traza del primer cuadro** (`TEKIUM_EXIT_AFTER_FIRST_RENDER`) dice ahora el idioma de la interfaz. Solo dice uno
  distinto del inglés si encontró su catálogo, así que comprueba el empaque sin mirar la ventana.
- **Resultado:** `TekiumCommander-0.5.0-macos-arm64.zip` (80 MB) y `-x64.zip` (81 MB).

| Comprobación | `arm64` | `x64` (Rosetta) |
|---|---|---|
| `codesign --verify --deep --strict` tras descomprimir | válido | válido |
| Solo lectura, `LANG=es_ES`: idioma, plugins, entrar a un zip | `es-ES`, 2, sí | `es-ES`, 2, sí |
| Solo lectura, `LANG=en_US` | `en` | — |
| Primer cuadro desde Terminal | 332 ms | 3 966 ms (primera traducción de Rosetta) |
| Con `open`, sin ruta: carpeta personal | sí, 319 a 461 ms | — |
| `spctl -a` (Gatekeeper) | rechazado, como se espera con firma ad hoc | — |

- **La primera vez que se abre con `open`, el primer cuadro tarda 5,2 s:** Gatekeeper evalúa el bundle nuevo. Las
  siguientes, 0,3 a 0,5 s.
- **Ícono:** las versiones de 16 y 32 px salen del dibujo chico y se leen bien. La serie de macOS queda centrada con
  su margen.
- **Pendiente, sin verificar:** qué idioma toma .NET cuando la app se abre desde el Finder, sin `LANG`.
  - En esta Mac la lista de idiomas empieza por inglés y la región es `en_HN`, y la app abre en inglés, como
    corresponde.
  - Si .NET sigue la región y no la lista de idiomas, alguien con el español primero y una región en inglés vería la
    app en inglés.
  - Comprobarlo exige cambiar la configuración global de idioma, y no se hizo sin pedirlo. Es de ADR 0009, no del
    empaque.

## Paso 2: hecho

- **Idiomas:** `LanguageCatalogs` busca en varias carpetas, primero `<datos>/lang/` y después la incluida.
  - El orden es por cultura: `es-MX` en cualquiera de las dos gana a `es` del usuario. Un catálogo regional incluido
    es más preciso que uno general del usuario.
  - Un catálogo del usuario mal formado se salta, y se usa el incluido de la misma cultura.
  - La lista de idiomas para elegir junta las dos carpetas, sin repetir.
- **Plugins:** `PluginHost.LoadAll` recibe varias carpetas, primero la incluida y después `<datos>/plugins/`. Un id ya
  cargado se rechaza como `DuplicateId`, que la app deja en la traza.
- **`<datos>`** es la carpeta de `DataDirectory`: `~/Library/Application Support/TekiumCommander` en macOS. Si
  `lang/` o `plugins/` no existen, no pasa nada, y la app no las crea.
- **Tests:** 6 de catálogos (`LanguageCatalogsTests`) y 2 de plugins (`PluginHostTests`), escritos antes del código.
- **Comprobado con el `.app` en solo lectura** y un `HOME` de prueba: un `fr.po` del usuario pone la app en `fr-FR`, y
  una copia del plugin de archivos en `<datos>/plugins/` no se carga (2 plugins, no 3).
