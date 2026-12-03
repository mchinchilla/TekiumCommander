# 0030 — Windows con Velopack: instalador y portable armados desde macOS

**Estado:** aceptada · 2026-12-03 · M6

## Contexto

El ADR 0025 §4 pedía un `.zip` portable para Windows, armado desde macOS, y dejaba el instalador (MSI o MSIX) para
cuando hubiera una máquina Windows o una CI. Al empezar el paso, el usuario pidió **usar Velopack**: un `Setup.exe` que
instala por usuario sin pedir permisos de administrador, y un `.zip` portable. Velopack también deja preparado el camino
de las actualizaciones (paquete completo, deltas, feed).

Antes de agregar la dependencia (`CLAUDE.md`) se revisó el paquete `Velopack` 1.2.161:

- MIT;
- su versión `net10.0` no tiene dependencias;
- declara `IsTrimmable`;
- lee JSON con un `JsonSerializerContext`.

Solo lo referencia `Host`, que no está bajo la invariante 1, y aun así no usa reflection.

## Decisión

### Herramienta

- **`vpk` 1.2.161 como herramienta local**, fijada en `dotnet-tools.json`. El script corre `dotnet tool restore`.
- **Arma para Windows desde macOS con la directiva `[win]`.** Sin ella, `vpk` empaqueta para el sistema donde corre.

### Identidad (durable)

| Campo | Valor | Por qué |
|---|---|---|
| `--packId` | `TekiumCommander` | De él dependen la carpeta de instalación, la entrada para desinstalar y las actualizaciones. No se cambia |
| `--packTitle` | `TekiumCommander` | Marca (invariante 8) |
| `--packAuthors` y `Company` | `Tekium` | El editor que muestra Windows, el mismo de `com.tekium.commander` en macOS |
| `--channel` | `win-x64`, `win-arm64` | Un feed por arquitectura, para que una actualización nunca cruce de una a otra |
| `--shortcuts` | `StartMenuRoot` | Velopack pone también uno en el escritorio por defecto. Un gestor de archivos se abre desde el menú o la barra de tareas |

### Dónde queda cada cosa

- **La app se instala en `%LocalAppData%\TekiumCommander\current`.** Ahí escribe Velopack, no la app.
- **Los datos del usuario no se tocan al actualizar ni al desinstalar.** `settings.json`, `lang/`, `plugins/` y
  `modules/` siguen en `%APPDATA%\TekiumCommander`, que es Roaming y otra carpeta (`DataDirectory`, ADR 0025 §2).
- **Lo que se ponga dentro de la carpeta de instalación se pierde con la siguiente actualización.** Lo mismo que ya
  decía el ADR 0025 §2: lo del usuario va en su carpeta de datos.
- **El portable trae en la raíz el lanzador de Velopack y `Update.exe`,** y la app en `current/`. Usa la misma carpeta
  de datos.

### Ícono y metadatos del `.exe`

- **`assets/icons/TekiumCommander.ico`:** siete tamaños de 16 a 256 px, con los PNG de `assets/icons/png` tal cual.
  - Lo genera `packaging/icons/render.sh` y se guarda en el repositorio, igual que los PNG.
  - El `.ico` no necesita rasterizar nada, solo empaqueta los PNG.
- **`ApplicationIcon` solo con un RID de Windows.** En los demás sistemas agregaría un recurso que nadie usa.
  - **El SDK de .NET 11 escribe el ícono, la versión y el manifiesto en el `.exe` desde macOS.** La advertencia
    NETSDK1074 de versiones anteriores ya no aparece.
- **`Product`** = `TekiumCommander` y **`Company`** = `Tekium`, para las propiedades del archivo.
- **`packaging/windows/pe-resources.py`** lee el directorio de recursos del PE y falla si falta el ícono, su grupo o la
  versión. Lo revisa en cinco ejecutables:
  - el de `publish`;
  - el `Setup.exe`;
  - el lanzador y la app del portable;
  - la app del paquete completo.

  Además se comprobó que los PNG de nuestro ícono están dentro del `Setup.exe` y del `.exe`: no es el ícono por defecto
  de Velopack.

### El gancho de Velopack en `Main`

- **`VelopackApp.Build().Run()` atiende los argumentos con que el instalador y el actualizador lanzan la app**
  (`--veloapp-install`, `--veloapp-updated`, `--veloapp-obsolete`, `--veloapp-uninstall` y sus equivalentes
  `--squirrel-*`). Ejecuta el gancho y termina el proceso. Comprobado en macOS: con cada argumento la app termina con
  código 0 y sin ventana, así que ninguno se toma por una carpeta.
- **Solo se llama cuando llega uno de esos argumentos.** En un arranque normal, `Run()` costó **20 ms**, y 198 ms la
  primera vez: el primer cuadro pasó de 328 a 352 ms (mediana de 9). Sin un feed de actualizaciones no tendría nada que
  hacer.
  - Con la llamada condicionada, la mediana queda en 328 ms contra 338 ms del commit anterior, dentro del ruido.
  - `vpk` sigue reconociendo la llamada en `Main` ("Verified VelopackApp.Run()").
- **Cuando lleguen las actualizaciones, esto se revisa.** Aplicar al arrancar una actualización ya descargada necesita
  `Run()` en cada inicio, y ese costo habrá que medirlo en Windows.

### Licencias

- **`licenses/Velopack-MIT.txt`** viaja junto al ejecutable en los tres sistemas, porque la biblioteca va en todos. El
  paquete NuGet no trae el archivo: se copió del repositorio de Velopack.
- **La licencia de Inter sigue pendiente** (ADR 0027).

### Script

`packaging/windows/build.sh [x64|arm64]`:

1. Publica con el composite R2R de D7.
2. Comprueba que estén `lang/`, `plugins/` y `licenses/`, y los recursos del `.exe`.
3. Ejecuta `vpk [win] pack`.
4. Vuelve a comprobar dentro del portable y del paquete completo.
5. Copia los dos paquetes con el nombre del ADR 0025 §1 a `artifacts/packages`:
   `TekiumCommander-<versión>-windows-<arq>-setup.exe` y `-portable.zip`.

Deja la salida completa de Velopack (paquete completo `.nupkg`, `releases.win-<arq>.json`) en
`artifacts/windows/<arq>/releases`, para cuando haya actualizaciones.

| Arquitectura | Instalador | Portable |
|---|---:|---:|
| x64 | 84 MB | 77 MB |
| arm64 | 79 MB | 73 MB |

El binario de arm64 es arm64 (máquina `0xAA64` en el PE), tanto el lanzador como la app y `coreclr.dll`.

## Sin verificar (no hay Windows aquí)

- **Instalar, desinstalar, accesos directos y el gancho:** que la instalación lance la app con `--veloapp-install` y
  que termine. En macOS sí termina.
- **SmartScreen y la firma:** el instalador y los `.exe` van **sin firmar**. `vpk` lo avisa: "241 file(s) will not be
  signed". SmartScreen mostrará "Windows protegió su PC" hasta que haya firma de código (`--signTemplate`) y
  reputación. **Como en macOS con la firma ad hoc, M6 no queda cumplido en Windows sin firma.**
- **El ícono de la ventana y de la barra de tareas al ejecutar.** Windows debería tomarlo del `.exe`. No se define
  `Window.Icon` a ciegas: si hace falta, se agrega tras probarlo.
- **Los textos del instalador son de Velopack, no del catálogo.** Son pocos y los muestra un ejecutable ajeno; si hace
  falta traducirlos, se verá con Windows delante.

## Alternativas descartadas

- **El `.zip` armado a mano del ADR 0025 §4:** Velopack da el mismo portable y además el instalador y el camino de las
  actualizaciones, sin máquina Windows.
- **MSI o MSIX:** necesitan herramientas de Windows para armarse. MSIX, además, exige firma para instalarse.
- **Llamar a `Run()` en cada arranque, como sugiere Velopack:** 20 ms sin ningún beneficio mientras no haya
  actualizaciones.
- **Generar el `.ico` en cada empaquetado:** el `.ico` es un artefacto de los PNG, que ya están en el repositorio. Así
  Windows se empaqueta en cualquier sistema sin rasterizador.

## Siguientes pasos (no hechos)

- **Actualizaciones:** un feed (por ejemplo, los releases de GitHub con `vpk upload`), `UpdateManager` en la app y la
  medición de `Run()` en Windows.
- **macOS y Linux con Velopack:**
  - `vpk` arma en macOS un `.pkg` y firma o notariza.
  - En Linux arma un AppImage.
  - El ADR 0025 §5 (Linux) se puede replantear con esto.
