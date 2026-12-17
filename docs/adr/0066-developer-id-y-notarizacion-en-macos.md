# 0066 — macOS con Developer ID y notarización: el `.app`, el `.zip` y los `.pkg`, en el CI con un llavero propio

**Estado:** aceptada · 2026-12-17 · M6 · el 2026-12-17 el usuario renovó su membresía del Apple Developer Program
(individual, Team ID `C9Y6L4V8MD`), creó los certificados y la API key, y pidió el ADR, `build.sh` y el workflow ·
verificada y publicada desde la 0.5.164

## Contexto

Hasta ahora la app de macOS iba firmada ad hoc (ADR 0034, 0049). Gatekeeper la bloquea: desde macOS Sequoia ya no
basta con clic derecho → Abrir, hay que ir a Ajustes del Sistema → Privacidad y seguridad → Abrir igualmente. M6 pedía
un `.app` firmado de verdad.

En Windows no se firma (ADR 0065, rechazada): el usuario no paga por firmar ahí. En macOS sí paga los 99 USD anuales
del programa de Apple, porque renovó una membresía que ya tenía.

## Decisión

### 1. Las credenciales

| Qué | Para qué | Dónde |
|---|---|---|
| **Developer ID Application** (vence el 2028-01-16) | Firmar el `.app` y todo lo que lleva adentro | `.p12` en `~/.tekium-signing` y en el llavero de sesión del usuario; secreto `APPLE_DEVELOPER_ID_APPLICATION_P12` |
| **Developer ID Installer** (vence el 2028-01-16) | Firmar los `.pkg` | `.p12` igual; secreto `APPLE_DEVELOPER_ID_INSTALLER_P12` |
| Contraseña de los dos `.p12` | | `~/.tekium-signing/p12-password`; secreto `APPLE_P12_PASSWORD` |
| **API key de App Store Connect**, rol *Developer* (Key ID `KZ777UMJSZ`) | Notarizar con `notarytool`, sin la contraseña de la cuenta | `.p8` en `~/.tekium-signing`; perfil `TekiumCommander` en el llavero; secretos `APPLE_NOTARY_KEY_P8`, `APPLE_NOTARY_KEY_ID`, `APPLE_NOTARY_ISSUER_ID` |

Las claves privadas se generaron con `openssl` en la Mac del usuario y nunca salieron de ella. Apple solo recibió las
solicitudes (CSR). El `.p8` se descarga una sola vez: `~/.tekium-signing` necesita un respaldo fuera de la Mac. Los
secretos de GitHub llevan los `.p12` y el `.p8` en base64.

Estos certificados vencen el 2028-01-16, poco más de un año después de creados. Antes de esa fecha hay que crear otros y cambiar los dos secretos. Lo ya
firmado y notarizado sigue abriéndose después del vencimiento, porque lleva sello de tiempo.

### 2. `build.sh`: Developer ID si el entorno lo dice, ad hoc si no

Tres variables, que van juntas o ninguna:

- `TEKIUM_MAC_SIGN_APP`: "Developer ID Application: …"
- `TEKIUM_MAC_SIGN_INSTALL`: "Developer ID Installer: …"
- `TEKIUM_MAC_NOTARY`: un perfil de `notarytool store-credentials`

Con ellas, `vpk [osx] pack` recibe `--signAppIdentity`, `--signInstallIdentity` y `--notaryProfile`. Firma en
profundidad con hardened runtime, notariza el `.app`, lo grapa, arma el portable y el `.pkg`, firma el `.pkg`, lo
notariza y lo grapa. Sin ellas, sigue `--signAppIdentity -` y todo queda como antes. Con una o dos de ellas, el script
se niega: una versión a medio firmar pasaría aquí y fallaría en la Mac de un usuario.

Con Developer ID, `build.sh` exige además que Gatekeeper acepte el `.app` (`spctl --assess --type execute`) y el `.pkg`
(`--type install`), y que los dos lleven el ticket grapado (`stapler validate`). También que el `.zip` vuelto a armar
sin atributos extendidos conserve el ticket del `.app`.

**Antes de `vpk`, `build.sh` firma cada Mach-O de `Contents/Resources`** con Developer ID, hardened runtime y sello de
tiempo. `codesign --deep` solo llega al código que está en las carpetas de código del bundle. Desde el ADR 0049, las
bibliotecas nativas viven en `Resources`, y quedan selladas como recursos pero no firmadas como código. La primera
notarización, del 2026-12-17, salió `Invalid` por eso: `libAvaloniaNative.dylib` y las cuatro copias de
`libpdfium.dylib` estaban "not signed with a valid Developer ID certificate" y sin "secure timestamp". De los 28
Mach-O, los demás pasaron porque ya traían el Developer ID de Microsoft. Ahora llevan también el nuestro: todo lo que
sale del proyecto queda firmado por un mismo equipo.

Los *entitlements* no cambian (ADR 0025 §3): `allow-jit` para el runtime y `disable-library-validation`. Este último
quizá no haría falta con Developer ID, pero se queda porque la carpeta de plugins del usuario puede traer bibliotecas
nativas firmadas por otros, o sin firmar, y la validación de bibliotecas las rechazaría. Notarizar no lo impide.

### 3. `universal.sh`: se firma y notariza por su cuenta

El `.pkg` universal se arma desarmando los dos de `vpk` y renombrando sus componentes, y eso quita la firma de cada
uno. Con `TEKIUM_MAC_SIGN_INSTALL` y `TEKIUM_MAC_NOTARY`, `productbuild --sign` firma la distribución, que después se
notariza, se grapa y pasa por `spctl`. Los `.app` de adentro ya están notarizados.

### 4. El workflow: un llavero del propio run

`vpk` 1.2.161 no tiene `--keychain`. `codesign` busca la identidad en la lista de llaveros y `notarytool` encuentra el
perfil en el llavero predeterminado. Por eso el job `macos`:

1. Crea `$RUNNER_TEMP/signing.keychain-db` con una contraseña aleatoria del run, lo desbloquea por 6 horas y lo deja
   primero en la lista y como predeterminado.
2. Importa los dos `.p12` y da acceso a `codesign`, `productsign`, `productbuild` y `pkgbuild` sin que aparezca un
   diálogo (`set-key-partition-list`).
3. Guarda el perfil `TekiumCommander` con el `.p8` y borra el archivo.
4. Saca los nombres de las identidades del propio llavero, sin escribirlos en el workflow, y los deja en `GITHUB_ENV`
   junto con el perfil.
5. Al final, pase lo que pase, borra el llavero.

**Un tag sin los secretos falla.** Una versión publicada nunca sale ad hoc. Un "Run workflow" sin secretos avisa y
firma ad hoc, como antes. Los PR de forks no corren este workflow: solo lo disparan los tags `v*` y el botón.

`macos-install` instala el universal en Apple silicon y en Intel. Si la app viene firmada con Developer ID, exige
además que Gatekeeper la acepte y que tenga el ticket.

### 5. Los plugins, sin copias para otros sistemas

Al firmar aparecieron cuatro `libpdfium.dylib` en el bundle de arm64, una de ellas de x64, y cada plugin llevaba
carpetas `osx-x64/`, `win-x64/` o `linux-x64/` con copias enteras de sí mismo: 54 MB de plugins en lugar de 16. Venía
de `CopyPlugins` del Host. El SDK anida las salidas por RID de un plugin dentro de la salida sin RID
(`bin/Release/net11.0/osx-x64/`), y cuando la solución compila el plugin sin RID, el Host copiaba ese árbol entero.
Además nunca borraba lo que una compilación anterior había dejado en `plugins/<carpeta>`, y `PublishPlugins` publica
esa carpeta completa.

Se reprodujo en un checkout limpio: un publish, un `dotnet build -c Release` de la solución y otro publish. El CI solo
publica, así que sus paquetes no deberían tenerlo, pero cualquier build local lo arrastraba. Ahora `CopyPlugins`:

- no copia las carpetas de primer nivel con nombre de RID (`osx-x64/`, `linux-musl-arm64/`…);
- borra de `plugins/<carpeta>` lo que el plugin ya no tiene, antes de copiar.

Las 16 pruebas del visor de PDF y las 31 de carga de plugins pasan. En desarrollo la biblioteca sigue en
`runtimes/<rid>/native/`; al publicar con `-r`, en la raíz de la carpeta del plugin (ADR 0037 §6).

### 6. Actualizaciones

ADR 0034 dejaba pendiente que, con Developer ID, el bundle que deja una actualización pasara `codesign --verify`.
ADR 0049 lo resolvió: en `Contents/MacOS` solo quedan Mach-O y enlaces, y el resto, en `Resources`, queda sellado en
`CodeResources`, sin atributos extendidos que el `-full.nupkg` perdería. Lo descargado por `UpdateMac` no lleva
cuarentena, así que Gatekeeper no lo vuelve a evaluar.

## Verificación

En esta Mac (arm64), el 2026-12-17, con la versión 0.5.161 y las variables del §2:

- **arm64 y x64:** `vpk` firmó y notarizó el `.app` y el `.pkg` de cada una (`Accepted`, cada uno en alrededor de un
  minuto), con los tickets grapados. `build.sh` comprobó con `spctl` y `stapler validate` el `.app`, el `.pkg` y el
  `.zip` vuelto a armar.
- **Universal:** firmado por `productbuild`, notarizado (`Accepted`) y grapado. `spctl --assess --type install` lo
  acepta con `source=Notarized Developer ID`.
- **Como lo recibe un usuario:** se marcó el `.zip` de arm64 con `com.apple.quarantine`, como lo deja un navegador, y
  se descomprimió con `ditto`, con lo que la app heredó la cuarentena. `spctl` acepta el `.app`
  (`source=Notarized Developer ID`). Arrancó con hardened runtime y con los 9 plugins cargados, y dibujó la primera
  ventana en 553 ms.
- **En GitHub** (run 50144505863, "Run workflow" sin tag, 0.5.163): el llavero del run se armó desde los secretos y
  `build.sh` firmó con Developer ID. Las cinco notarizaciones salieron `Accepted`: el `.app` y el `.pkg` de cada
  arquitectura, y el universal. El job `macos` tardó 14,5 minutos. `macos-install` instaló el universal en Apple
  silicon y en Intel; en los dos, `spctl` aceptó la app (`source=Notarized Developer ID`), el ticket estaba grapado y
  la app arrancó.

- **Publicado:** la 0.5.164 (tag `v0.5.164`, run 50148683308) es el primer Release con los paquetes de macOS
  firmados y notarizados. El job de instalación en Apple silicon se canceló la primera vez porque GitHub no consiguió
  un runner de arm64 en 15 minutos. Se relanzó, pasó, y el Release se publicó.

- **Actualización de ad hoc a notarizada, en la Mac del usuario:** la 0.5.156 ad hoc de `/Applications` se actualizó
  sola a la 0.5.164. Velopack bajó el delta, lo aplicó en 3,8 s, `UpdateMac` reemplazó el bundle ("Package version
  0.5.164 applied successfully") y volvió a abrir la app en la carpeta donde estaba. El bundle que quedó pasa
  `codesign --verify --deep --strict` y `spctl` lo acepta con `source=Notarized Developer ID`, con el ticket grapado.
  Lleva los 9 plugins, una sola `libpdfium.dylib` (15 MB de plugins) y la licencia MIT. Era lo que el ADR 0034
  temía: el sello del bundle sobrevive a una actualización.

El 2026-12-17 el usuario dio la notarización por verificada con esto, sin la prueba del doble clic en una Mac ajena
(PLAN.md). Queda por ver una actualización de Velopack entre dos versiones notarizadas: la primera será de la 0.5.164
a la siguiente.

## Consecuencias

- Un release de macOS hace tres notarizaciones: el `.app` y el `.pkg` de cada arquitectura (lo hace `vpk`) y el
  universal. Cada una es un viaje a Apple, de uno a unos pocos minutos.
- 99 USD al año mientras se quiera publicar versiones notarizadas, y certificados nuevos antes de que venzan.
- Quien compile desde el código sigue obteniendo una app ad hoc, sin tocar nada.

## Alternativas descartadas

- **`--keychain` de `vpk`:** no existe en 1.2.161, que es la versión fijada. El llavero predeterminado cumple la misma
  función.
- **Notarizar con la cuenta de Apple y una contraseña de app:** la API key no depende del usuario ni de su contraseña,
  y se puede revocar sola, sin tocar la cuenta.
- **Firmar con el equipo de un amigo:** solo su titular puede crear certificados Developer ID, y macOS mostraría su
  nombre.
- **Quitar `disable-library-validation`:** ver §2.
