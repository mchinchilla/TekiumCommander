# 0032 — Actualizaciones con Velopack: feed https configurable, búsqueda diaria desactivable

**Estado:** aceptada · 2026-12-03 · M6

## Contexto

Los ADR 0030 y 0031 dejaron Windows y Linux empaquetados con Velopack, con la salida de cada release guardada para
"cuando haya actualizaciones". El usuario pidió seguir con ellas y decidió dos cosas:

- **El feed es una URL configurable**, en cualquier servidor HTTP estático (S3, R2, nginx, Pages). El repositorio de
  GitHub es privado, así que sus Releases no sirven sin un token.
- **La búsqueda es automática y desactivable**: una vez al día como mucho, después del primer cuadro, con un
  interruptor en Settings.

## Decisión

### De dónde salen las actualizaciones

El primero que esté definido:

1. **`TEKIUM_UPDATE_FEED`** (variable de entorno). Acepta cualquier URL o carpeta. Es para probar una actualización de
   punta a punta; un usuario no la necesita.
2. **`updates.feed` en `settings.json`**, la dirección del usuario. **Solo `https`.**
3. **La dirección fijada al publicar** con `TEKIUM_FEED_URL=https://… packaging/<so>/build.sh`. El script la pasa como
   `-p:TekiumUpdateFeed`, que termina en `TekiumCommander.runtimeconfig.json` y se lee con `AppContext.GetData`. No
   usa reflection. **Solo `https`.**

**No hay ninguna dirección por defecto.** Sin ninguna de las tres, la app nunca se conecta. Elegir el servidor y su
URL le corresponde al usuario.

**Por qué solo `https`:** ni los paquetes ni el feed están firmados. Por `http`, o desde una carpeta que cualquiera
puede escribir, quien esté en medio puede entregar un paquete con su propio código. Una URL que no sea `https` se
ignora al leer `settings.json` (`SettingsCodec.IsUpdateFeed`) y hace fallar el script de empaque.

### Qué se envía

Comprobado con un servidor de prueba: una sola petición, `GET <feed>/releases.<canal>.json?arch=arm64&os=linux&rid=linux-arm64`,
con `User-Agent: Velopack/1.2.161`.

- **No se envía** la versión instalada, ningún identificador de la app ni del usuario.
- Después, si hay una versión nueva, se descarga su paquete.

### Cuándo se busca

- **Después del primer cuadro, de los plugins y de las mediciones**, nunca en el camino al arranque, y fuera del hilo
  de la interfaz.
- **Como mucho una vez al día** (`UpdateSchedule`, con TDD en Core).
  - Una última búsqueda con fecha futura (el reloj se atrasó, el archivo se copió de otra máquina) cuenta como vencida:
    esperar podría significar no buscar nunca.
  - Solo cuenta una búsqueda que terminó: el feed dijo que no hay nada nuevo, o la actualización ya está descargada.
    Si la búsqueda o la descarga fallan (sin red, feed roto, checksum), se intenta en el siguiente arranque.
- **La fecha de la última búsqueda va en su propio archivo**, `<datos>/last-update-check`, no en `settings.json`:
  escribir una vez al día no debe reescribir el archivo que el usuario edita.
  - Leerlo y escribirlo devuelve unions (`LastCheckRead`, `LastCheckWrite`), sin tragar excepciones (invariante 3).
  - Si no se puede leer, la búsqueda cuenta como vencida. Si no se puede escribir, queda en el log y mañana se busca
    un día antes. Las dos opciones están del lado seguro.
- **`updates.check: false`** la apaga. El interruptor está en Settings ("Buscar actualizaciones una vez al día"), que
  también tiene "Buscar ahora". Ese botón busca aunque la búsqueda automática esté apagada o no haya vencido.
- **Una copia no instalada no hace nada**, ni se conecta ni escribe: `dotnet run`, por ejemplo. El `.app` de macOS
  cuenta como instalado desde el ADR 0034.

### Qué ve el usuario

- **Descarga en silencio** la versión nueva. En Settings se ve el avance.
- **Al terminar aparece una franja abajo**, "La versión X está lista para instalarse", con **Reiniciar ahora**.
  - El botón queda deshabilitado mientras corre una copia, un movimiento o un borrado: Velopack cierra el proceso al
    instante y cortaría la operación a medias. El tooltip explica por qué.
  - Al reiniciar, la app vuelve a abrir donde estaba el panel izquierdo, si era el disco local.
- **Cerrar la app también instala** lo descargado (`WaitExitThenApplyUpdates`, silencioso y sin volver a abrir).
- **Si algo falla, se dice**: "No se pudieron buscar actualizaciones: …". Después de la frase traducida va el texto del
  sistema, que no se traduce.

### Arquitectura

- **Un puerto en `App`, `IAppUpdater`, y el adaptador en `Host`, `VelopackUpdater`.** Solo `Host` referencia Velopack
  (invariante 5).
- **Todo resultado esperado es una union, sin rama `_`:**
  - `UpdaterState(UpdatesNoFeed, UpdatesNotInstalled, UpdatesInstalled)`;
  - `UpdateCheck(…, UpToDate, UpdateAvailable, UpdateFailed, UpdateCancelled)`;
  - `UpdateDownload`;
  - `UpdateApply`.
- **Velopack lanza excepciones por cosas esperadas** (sin red, un feed que no parsea, un checksum que no coincide, una
  carpeta sin permiso). El adaptador las convierte en `UpdateFailed` con el mensaje. Cualquier otra excepción es un bug
  y sigue su camino.
- **`UpdatesViewModel`** decide cuándo buscar y qué mostrar. Se prueba con un actualizador falso: 13 pruebas.

### `VelopackApp.Run()` sigue fuera del arranque normal

**El ADR 0030 dejaba esto para revisar.**

- **`UpdateManager` sin `Run()` falla**: "No VelopackLocator has been set". Pasó en la prueba real: la app se cerró.
- **Se le pasa un locator propio**, `VelopackLocator.CreateDefaultForPlatform()`, al crear el `UpdateManager`. Eso
  ocurre fuera del hilo de la interfaz y solo cuando hay feed.
- **No se aplica nada al arrancar.** Lo descargado se instala al reiniciar o al cerrar, así que la aplicación
  automática al inicio que hace `Run()` no hace falta. Los 20 ms del ADR 0030 se siguen ahorrando.

### Empaque

- **`build.sh` ya no borra `releases/`.** `vpk` necesita los releases anteriores para generar el delta y un
  `releases.<canal>.json` que los liste todos.
  - **Volver a empaquetar una versión que ya está** (algo normal mientras se desarrolla) empieza esa carpeta de cero, y
    el script lo avisa: `vpk` se niega a repetir una versión.
- **`TEKIUM_VERSION`** empaqueta otra versión sin tocar el `.csproj`, para tener una actualización contra la cual
  probar.
  - Llega como `-p:TekiumVersion`, que solo lee el `.csproj` de Host.
  - `-p:Version` es global: llegaba a todos los proyectos, contrato de plugins incluido (se vio
    `Tekium.Commander.Abstractions/9.9.9` en el `deps.json`), y la versión del contrato es del contrato (ADR 0015).
- **Deltas:**
  - **Linux:** se generan en el contenedor, al que se agregó `zstd`. El delta de 0.5.0 a 0.5.1 pesó 0.5 MB, contra
    72 MB del paquete completo.
  - **Windows armado en macOS:** no hay `zstd`, así que va sin delta (`--delta None`) y el script lo avisa. Cada
    actualización descarga el paquete completo hasta que se arme con `zstd`.
- **Lo que se sube al servidor** es el contenido de `artifacts/<so>/<arq>/releases`: los `.nupkg`, los
  `releases.<canal>.json` y `assets.<canal>.json`. **La app no sube nada, y yo tampoco subí nada.**

## Verificación

**Prueba real en Linux arm64** (`packaging/linux/update-test.sh`), en un contenedor:

- Se partió de un AppImage 0.5.0 con permisos de escritura, como el de un usuario, y un feed con 0.5.0 y 0.5.1.
- La 0.5.0 buscó, descargó la 0.5.1 y mostró la franja (captura revisada).
- **Cerrar con F10** instaló la 0.5.1: el AppImage cambió y por dentro dice 0.5.1.
- **Reiniciar ahora** instaló y volvió a abrir la 0.5.1 en `/usr/share`. Al volver no apareció la franja: la búsqueda
  del día ya estaba hecha.
- **La primera actualización de un AppImage baja el paquete completo, no el delta.** Velopack lo dice: no hay un
  paquete base local con el que aplicarlo. Los siguientes se guardan en `/var/tmp/velopack/TekiumCommander/packages`,
  así que las siguientes actualizaciones sí pueden usar delta mientras `/var/tmp` se conserve.
- **En la carpeta de datos solo quedó `last-update-check`.** Velopack lleva su registro en `/tmp/velopack_TekiumCommander.log`.

**Fallos con el adaptador real** (`packaging/linux/update-failures.sh`), en un contenedor:

| Caso | La app | Excepción sin manejar | Se registró la búsqueda |
|---|---|---|---|
| Feed en una carpeta que no existe | sigue | no | sí: Velopack lo toma como un feed vacío ("al día") |
| Puerto que rechaza la conexión | sigue | no | no |
| `releases.*.json` corrupto | sigue | no | no |
| AppImage de solo lectura y "Reiniciar ahora" | vuelve a abrirse en la versión vieja | no | sí: la descarga terminó |

- **La carpeta inexistente** solo puede venir de `TEKIUM_UPDATE_FEED`, el atajo de pruebas: `settings.json` solo
  acepta `https`.
- **El AppImage de solo lectura no se puede reemplazar.** Velopack pide elevar permisos, no hay con qué y lo deja
  escrito en su registro. La app no se entera. Al día siguiente vuelve a descargar y vuelve a fallar.

**Otras comprobaciones:**

- **macOS sin instalar, con un feed:** ni falla ni escribe nada. Era el `.app` de `build-app.sh`; desde el ADR 0034
  macOS se actualiza como los otros dos.
- **Primer cuadro** (carpeta de 100 000 archivos con vnodes vivos, el mejor caso; mediana de 9 corridas intercaladas):
  324 ms antes y 322 ms ahora. Sin cambio.
- **Pruebas:** codec y calendario en Core (TDD); el modelo de vista y la sección de Settings en App.

## Sin verificar

- **Windows:** instalar, buscar, descargar y aplicar. Se armaron dos releases seguidos sin errores, pero no hay
  Windows aquí.
- **Un AppImage de solo lectura con un escritorio real:** ahí Velopack pide la contraseña (pkexec) en vez de fallar.
- **Un servidor `https` real** con su certificado. Se probó con una carpeta y con un `http` local.
- **x64.**

## Alternativas descartadas

- **GitHub Releases del repositorio:** es privado.
- **Llamar `Run()` en cada arranque para aplicar al inicio:** 20 ms en todos los arranques, cuando el reinicio y el
  cierre ya instalan.
- **Guardar la última búsqueda en `settings.json`:** reescribiría a diario un archivo que el usuario edita a mano.
- **Aceptar `http` o una carpeta en `settings.json`:** sin firma, es entregar la máquina a quien esté en medio. Para
  pruebas está la variable de entorno.
- **Preguntar antes de descargar:** la descarga es en segundo plano y no instala nada sin un reinicio o un cierre.
  Quien no la quiera apaga la búsqueda.

## Siguientes pasos (no hechos)

- **Firmar:** código en Windows (`--signTemplate`), y verificar el feed o los paquetes antes de aceptar algo que no
  sea `https`.
- **Deltas en Windows:** armar con `zstd` (en el contenedor de Linux o instalándolo).
- ~~macOS con Velopack~~: hecho en el ADR 0034. Falta la notarización.
- **La URL real del feed:** la define el usuario y se pasa con `TEKIUM_FEED_URL` al publicar.
