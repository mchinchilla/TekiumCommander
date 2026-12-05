# 0034 — macOS con Velopack: `.app` firmado ad hoc, `.zip` y `.pkg`, con actualizaciones

**Estado:** aceptada · 2026-12-03 · M6

## Contexto

El ADR 0025 §3 armaba el `.app` a mano: `build-app.sh` firmaba ad hoc archivo por archivo y lo comprimía con `ditto`.
Esa copia no tenía con qué actualizarse: el ADR 0032 la trataba como "no instalada". Windows (ADR 0030) y Linux
(ADR 0031) ya usaban Velopack, y el usuario pidió seguir con macOS de la misma forma.

## Decisión

### `packaging/macos/build.sh` arma todo con `vpk`

Reemplaza a `build-app.sh` y tiene la misma forma que los scripts de Windows y Linux:

- `TEKIUM_VERSION` (llega a Host como `-p:TekiumVersion`) y `TEKIUM_FEED_URL`;
- la carpeta `releases/` se conserva para los deltas, y se empieza de nuevo si la versión ya está;
- sin `zstd`, `--delta None`.

Pasos:

1. **`dotnet publish -r osx-<arq>`**, el composite R2R de D7, y la revisión de lo que la app busca junto a sí.
2. **`Info.plist`** de `packaging/macos/` con la versión (`--plist`) y el `.icns` de la serie de macOS (`iconutil`),
   como en el ADR 0025 §3. El bundle id (`com.tekium.commander`) sale del plist: `vpk` no acepta `--bundleId` junto
   con `--plist`.
3. **`vpk [osx] pack --signAppIdentity -`**: `-` es la identidad ad hoc de `codesign`.
   - `vpk` arma el bundle a partir de `publish/` y agrega `UpdateMac` y `sq.version`.
   - Lo firma entero (`--deep`) con *hardened runtime* y los permisos de `TekiumCommander.entitlements`, que son los
     del ADR 0025 §3. `vpk` exige la extensión `.entitlements`.
   - Sin identidad, `vpk` no firma nada y el bundle queda sin sello.
4. **Revisión del portable:** se extrae con `ditto` y debe pasar `codesign --verify --deep --strict`. También se
   comprueba que estén `UpdateMac`, `lang/`, `plugins/`, las licencias y el ícono, y que la versión del plist sea la
   pedida.
5. **Salida en `artifacts/packages/`:**
   - `TekiumCommander-<versión>-macos-<arq>.zip`: el `.app`, para arrastrarlo a cualquier carpeta;
   - `TekiumCommander-<versión>-macos-<arq>.pkg`: el instalador.

   Se copian tal cual: rehacer el `.zip` con `zip` perdería las firmas guardadas en atributos extendidos.

### El instalador

- **`.pkg` de `vpk`.** Instala en `/Applications` como root, aunque también ofrece instalarlo solo para el usuario
  (`enable_currentUserHome`).
- **Al terminar abre la app.** Su `postinstall` borra la caché de paquetes de Velopack del usuario y abre la app
  (`VELOPACK_FIRSTRUN=1`, una variable, no un argumento: no se toma por carpeta).
- **No está firmado.** Gatekeeper lo bloquea igual que al `.app` ad hoc: hay que abrirlo desde Ajustes del Sistema ›
  Privacidad y seguridad (ADR 0025 §3).

### Actualizaciones

Con `UpdateMac` dentro del bundle, la app instalada ya cuenta como instalada para el ADR 0032: busca, descarga y
aplica igual que en Windows y Linux. El canal es `osx-<arq>`.

## Verificación (arm64, en esta Mac)

- **Firma:** el portable pasa `codesign --verify --deep --strict`. El ejecutable lleva `adhoc,runtime` y los dos
  permisos, y `UpdateMac` y las `.dylib` también van firmados.
- **Arranca y carga los dos plugins.** x64 también, bajo Rosetta.
- **Primer cuadro igual que con `build-app.sh`.** Carpeta de 100 000 archivos con vnodes vivos (el mejor caso),
  mediana de 11 corridas intercaladas sin contar el primer arranque de cada una: 326.6 ms antes y 328.6 ms ahora.
- **Actualización 0.5.0 → 0.5.1, con un `HOME` falso y un feed local:**
  - la 0.5.0 portable, en una carpeta del usuario, buscó, descargó la 0.5.1 en
    `~/Library/Caches/velopack/TekiumCommander/packages` y registró `last-update-check`;
  - **`kill -TERM` no aplica nada:** cierra el proceso sin pasar por la salida de la app. La vía normal es F10 o
    Cmd+Q;
  - aplicada con `UpdateMac apply --package …`, que es lo que la app lanza al cerrar, el bundle quedó en 0.5.1, arrancó
    y cargó los plugins;
  - fuera del `HOME` falso no se escribió nada salvo la carpeta de trabajo de `vpk` en el temporal.

### Hallazgo: una actualización deja el sello roto

> **Resuelto por el [ADR 0049](0049-paquetes-en-github-releases.md):** en `Contents/MacOS` queda solo el ejecutable, todo lo
> demás va a `Resources`, y ninguna firma vive en atributos extendidos. Una actualización deja el sello válido.

- **Por qué.** `codesign` guarda la firma de lo que no es código dentro de `MacOS/` (las `.dll` de IL, los `.po`, el
  `.r2r.dll`) en atributos extendidos de cada archivo, y el `-full.nupkg` es un zip sin atributos.
- **El efecto.** El portable y el `.pkg` llegan sellados. El bundle que deja una actualización falla
  `codesign --verify --strict`: `System.Net.WebSockets.Client.dll` "is not signed at all".
- **Con firma ad hoc no impide nada:** la 0.5.1 aplicada arranca. Lo descargado por la app no lleva cuarentena, así
  que Gatekeeper no lo vuelve a evaluar.
- **Con Developer ID hay que resolverlo.** Opciones a medir entonces:
  - dejar en `MacOS/` solo los Mach-O y mover lo demás a `Resources/`, donde el sello lo cubre en `CodeResources` sin
    atributos;
  - o confirmar que macOS nunca vuelve a evaluar el bundle actualizado.

## Sin verificar

- **El clic real:**
  - F10 o Cmd+Q aplicando al cerrar;
  - "Reiniciar ahora" volviendo a abrir la 0.5.1.

  El código es el mismo que se probó en Linux, pero aquí no se mandaron teclas ni eventos de Apple, porque piden
  permisos en la máquina del usuario.
- **El `.pkg` instalado de verdad** (no se tocó `/Applications`). Tampoco la actualización de una copia de root: en
  Linux, Velopack pidió elevar permisos y, sin con qué, siguió con la versión vieja (ADR 0032).
- **La actualización de x64.**
- **Otra Mac:** el bloqueo de Gatekeeper al abrir el `.zip` o el `.pkg` descargados.

## Alternativas descartadas

- **Seguir con `build-app.sh` y agregar `UpdateMac` a mano:** habría que imitar lo que `vpk` arma (`sq.version`, el
  feed, el `.nupkg`) y mantenerlo al paso de Velopack.
- **Pasarle a `vpk` el `.app` ya firmado por `build-app.sh`:** `vpk` agrega `UpdateMac` y `sq.version` después de la
  firma y rompería el sello. Firmando él, el sello incluye lo que agrega.
- **Solo el `.pkg`:** instala como root, y entonces actualizar pide permisos. El `.zip` permite dejar la app en una
  carpeta del usuario, donde se actualiza sola.
