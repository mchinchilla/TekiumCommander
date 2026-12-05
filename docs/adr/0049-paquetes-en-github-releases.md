# 0049 — Paquetes en GitHub Releases, bundle de macOS sin metadatos y `.pkg` universal

**Estado:** aceptada · 2026-12-04 · M6 · enmienda [ADR 0032](0032-actualizaciones-con-velopack.md) y
[ADR 0034](0034-macos-con-velopack.md)

## Contexto

El usuario pidió cuatro cosas:

- que GitHub genere todos los paquetes con la versión correcta y publique tags y Releases;
- un paquete universal de macOS además del de ARM;
- que ninguno lleve `__MACOSX` ni `.DS_Store`;
- que las actualizaciones salgan de los Releases. El repositorio se hizo público para eso: un Release privado no se
  descarga sin un token, y un token dentro de la app lo puede sacar cualquiera.

Al revisar el paquete apareció el problema de fondo. El `.zip` de macOS llevaba 436 entradas `__MACOSX/._*`, y no eran
basura del Finder. Velopack ponía todo el publish en `Contents/MacOS`, y `codesign` guarda la firma de lo que no es
código ahí (DLL, `.po`, `.json`) en atributos extendidos de cada archivo. Un zip los guarda como `._`. Es la misma
causa que el ADR 0034 encontró detrás del sello roto después de actualizar.

## Decisión

### 1. El bundle lo arma `build.sh`, con solo el ejecutable en `Contents/MacOS`

- `Contents/MacOS` tiene:
  - el host de la app (`TekiumCommander`, Mach-O);
  - dos enlaces: `TekiumCommander.dll` y `libhostfxr.dylib` → `../Resources/…`;
  - lo que agrega `vpk`: `UpdateMac`, y `sq.version`, que `vpk` mismo deja como enlace a `Resources`.
- **Todo lo demás está en `Contents/Resources`**, incluidas las `.dylib` del runtime.
  - Funciona porque el host de .NET resuelve el enlace de la DLL principal y toma `Resources` como carpeta de la app.
    Desde ahí encuentra `libhostpolicy`, el runtime, `lang/` y `plugins/`.
  - Con solo las DLL en `Resources` y las `.dylib` en `MacOS` no arranca: busca `libhostpolicy` junto a la DLL ya
    resuelta.
- **El sello cubre `Resources` en `_CodeSignature/CodeResources`, sin atributos.**
  - Las `.dylib` de `Resources` conservan su firma de origen: la de Microsoft en `libcoreclr`, y la del enlazador en
    `libpdfium`.
  - `codesign --deep` no las vuelve a firmar.
  - `disable-library-validation` (ADR 0025) ya permitía cargarlas.
- `vpk` recibe el `.app` ya armado (`--packDir …/TekiumCommander.app`). Lo usa tal cual: el `Info.plist` y el `.icns`
  los pone `build.sh`. `vpk` agrega `UpdateMac` y firma.
- **El `.zip` publicado se rehace** con `ditto --norsrc --noextattr`. El de `vpk` copia cualquier atributo que
  encuentre, por ejemplo `com.apple.provenance`, que macOS pone a los archivos que escribió una herramienta marcada.
  - `build.sh` falla si el zip lleva `__MACOSX`, `.DS_Store` o `._`.
  - Lo descomprime con `unzip` común y exige `codesign --verify --deep --strict`.
- **En el `.pkg`**, un `__MACOSX` o un `.DS_Store` hacen fallar el build. Un `._` en el payload es cómo el `.pkg`
  transporta atributos: el instalador los aplica como atributos y nunca los deja como archivos. Por eso solo se avisa.
  En esta máquina, los 403 que aparecen son `com.apple.provenance`, que el sistema vuelve a poner aunque se borre.
- Se quitan del bundle los `.DS_Store`, `._*` y `__MACOSX` que hubiera en el publish antes de sellarlo.

### 2. Medido

| Qué | Resultado |
|---|---|
| `.zip` rehecho | 0 entradas `__MACOSX`, `._` o `.DS_Store` (antes 436); descomprimido con `unzip`, el sello es válido |
| Actualización 0.6.1 → 0.6.2 por delta (`UpdateMac patch` + `apply`) | los enlaces vuelven, el sello es válido, arranca y carga los 8 plugins |
| Actualización desde la estructura vieja (0.5.91 → 0.6.1) | igual: sello válido y 8 plugins |
| Idioma | arranca en `es-ES` y encuentra `lang/` |
| Primer cuadro, `/usr/lib`, mediana de 7 corridas intercaladas | 285,9 ms la estructura vieja, 286,5 ms la nueva |

**Esto resuelve el hallazgo del ADR 0034** («una actualización deja el sello roto»): ninguna firma vive ya en atributos
extendidos.

### 3. `.pkg` universal (`packaging/macos/universal.sh`)

- .NET no produce un binario universal, porque el código ReadyToRun es distinto para cada procesador.
- El universal junta los dos instaladores de `build.sh`:
  - cada componente con su propio identificador: `com.tekium.commander.arm64` y `.x64`;
  - una `Distribution` con dos opciones ocultas que elige `system.sysctl('hw.optional.arm64')`.
- Lo instalado se actualiza por su propio canal (`osx-arm64` u `osx-x64`), como si viniera de su propio `.pkg`.
- `installer -showChoicesAfterApplyingChangesXML` en Apple silicon elige arm64 y deja x64 deshabilitada.
- Pesa 178 MB.

### 4. Workflow `release.yml`

- **Se dispara con un tag `v*`.** «Run workflow» genera todo como artefactos de la corrida y no publica nada.
  - Los push normales siguen con `ci.yml`: build y pruebas.
  - El usuario eligió esto frente a publicar en cada push: cada corrida generando todo cuesta lo que cuesta.
- **El tag debe coincidir con la versión del commit** (`v` + `packaging/version.sh`): si no, falla antes de compilar.
  Por eso los checkouts son completos (`fetch-depth: 0`).
- **Trabajos:**
  - **macOS** (`macos-latest`): arm64 y x64 (este último compilado en cruzado) y el universal.
  - **Instalación del universal** en `macos-latest` y `macos-15-intel`:
    - instala con `sudo installer`;
    - exige la arquitectura de la máquina (`lipo -archs`) y el sello válido;
    - arranca la app.
    - En arm64, además, revisa el `.zip` descomprimido con `unzip`.
  - **Windows** (x64 y arm64) y **Linux** (AppImage x64 y arm64), en Ubuntu, con los scripts de siempre.
- **Deltas:** antes de empaquetar, `vpk download github` trae el último Release de cada canal.
- **Publicación:** el último trabajo crea el Release como borrador, sube todo y lo publica de una vez, así que
  `latest` nunca apunta a un Release al que le falta un canal.
- **Qué se publica:**
  - macOS: universal `.pkg`, arm64 `.zip` y `.pkg`;
  - Windows: `Setup.exe` y portable de x64 y arm64;
  - Linux: AppImage x64 y arm64;
  - y para las actualizaciones, los `-full.nupkg` y `-delta.nupkg` de esta versión y los `releases.<canal>.json`,
    `assets.<canal>.json` y `RELEASES-<canal>` de cada canal. Los nombres no chocan entre canales.
  - No se publica un `.zip` ni un `.pkg` sueltos de x64: el universal los cubre, como pidió el usuario.

### 5. Feed: `releases/latest/download` (enmienda ADR 0032)

- Los paquetes del workflow llevan `TEKIUM_FEED_URL=https://github.com/<repo>/releases/latest/download`. La app no
  cambia: le pasa esa URL a Velopack como siempre.
  - GitHub redirige `latest/download/<archivo>` al archivo del último Release publicado.
- El `releases.<canal>.json` de la versión N lista el full de N-1 (descargado para el delta), el full de N y el delta
  de N-1 a N.
  - Una copia en N-1 baja el delta.
  - Una copia más vieja no encuentra la cadena de deltas y baja el full de N, que está en el mismo Release.
- Los paquetes armados a mano sin `TEKIUM_FEED_URL` siguen sin buscar actualizaciones.

### 6. Cuántas descargas (`packaging/downloads.sh`)

- GitHub cuenta las descargas de cada archivo de un Release. El script las suma por Release y por uso:
  - **apps:** instaladores y portables;
  - **updates-delta / updates-full:** los paquetes de actualización;
  - **checks:** los `releases.<canal>.json`, que cada app abierta pide como máximo una vez al día.
- Son descargas, no personas.
- **Descuenta las del propio workflow.** Cada corrida, también las de prueba, baja de cada canal el feed y el full del
  Release que era el último en ese momento. El script cuenta las corridas que hubo mientras cada Release fue el último
  y resta esa cantidad de los full y de los feeds de cada canal.
- Las búsquedas solo crecen en el Release más reciente, porque `latest/download` apunta a él.

## Alternativas descartadas

- **Borrar los `._` del zip de `vpk`:** rompe el sello. Las firmas vivían ahí.
- **Una `.app` universal con las dos versiones y un lanzador:** pesa el doble y Velopack no sabe actualizarla.
- **`GithubSource` de Velopack:** pide un cambio en la app y no aporta nada mientras `latest/download` sirva.
- **Publicar en cada push a `main`:** el usuario eligió tags.

## Sin verificar

- **El workflow no se ha corrido.** Solo puede probarse en GitHub: primero con «Run workflow» y después con un tag.
- **La x64 no se ejecutó en esta máquina**, que no tiene Rosetta. La instalación en `macos-15-intel` es la prueba.
- **La actualización real desde GitHub** (descargar de `latest/download` y aplicar al cerrar). Probada aquí con
  paquetes locales.
- **Gatekeeper** con un paquete descargado de verdad (cuarentena) en otra Mac.
