# 0065 — Firma Authenticode en Windows: gratis, con SignPath Foundation, en dos rondas alrededor de `vpk pack`

**Estado:** rechazada · 2026-12-17 · M6 · el usuario decidió el 2026-12-17 no pagar por firmar, porque el proyecto es
de código abierto y nunca va a generar dinero. El mismo día eligió la licencia MIT (`LICENSE`) y después **descartó
firmar en Windows por completo**, también por SignPath: no es importante, y quien no quiera el aviso de Defender
puede compilar desde el código fuente. Los paquetes de Windows siguen sin firmar (ADR 0030), y M6 no depende de la
firma en Windows. El análisis queda abajo por si algún día se retoma.

## Contexto

El 2026-12-16 el usuario quiso instalar en un Windows 11 Pro el `Setup.exe` x64 que armó GitHub Actions. Edge lo
marcó como virus y lo borró. Bajado con Firefox, Windows lo puso en cuarentena al ejecutarlo. Falta el nombre exacto
de la amenaza, que está en Seguridad de Windows → Historial de protección.

El instalador y los `.exe` van **sin firmar** (ADR 0030, "Sin verificar"). Ahí fallan dos defensas distintas:

- **SmartScreen** juzga por reputación. Un archivo sin firma no tiene reputación, y como cada build cambia el hash,
  cada versión empieza de cero.
- **Defender** tiene detecciones heurísticas (las que terminan en `!ml`). El `Setup.exe` de Velopack es un stub con un
  paquete comprimido adentro, que se extrae en `%LocalAppData%` y arranca sin pedir permisos de administrador. Visto
  desde afuera, se comporta como un *dropper*.

La firma ataca las dos cosas: la reputación se acumula **por certificado** y no por hash, y un binario firmado por una
identidad verificada pesa distinto en la heurística. Pero no garantiza nada: Microsoft dice que la reputación de un
certificado nuevo "builds over time; initial warnings expected" (*code-signing-options*, 2026-11-10). Desde 2024
tampoco los certificados EV dan reputación inmediata.

Ninguno de los binarios de Velopack viene firmado. Lo revisé el 2026-12-17 en el paquete de `vpk` 1.2.161: `setup`,
`stub` y `update`, en sus tres arquitecturas, tienen vacía la tabla de certificados del PE.

## Decisión

### 1. Se firma con SignPath Foundation, que es gratis para código abierto

SignPath Foundation emite el certificado a su propio nombre y firma, sin costo, proyectos de código abierto. Sus
condiciones (signpath.org/terms) y cómo queda este proyecto frente a ellas:

| Condición | Estado |
|---|---|
| Licencia OSI, sin licencia dual comercial, para todos los componentes | Cumple: el proyecto es MIT desde el 2026-12-17. Las dependencias sí cumplen (Avalonia, SSH.NET, Jab, SharpCompress y CommunityToolkit son MIT; Markdig es BSD-2; PDFium es BSD/Apache; las fuentes son OFL) |
| Nada propietario | Cumple |
| Mantenido activamente y ya publicado en la forma que se firma | Cumple: hay Releases con `Setup.exe` desde el ADR 0049 |
| Compilado de forma verificable, en runners alojados por GitHub | Cumple: el job `windows` corre en `ubuntu-latest` |
| Cambios de terceros revisados por un miembro del equipo; cada firma aprobada a mano | Encaja: los releases salen solo de tags `v*` |
| MFA en GitHub y SignPath para todo el equipo | Hay que activarlo, si falta |
| Página con la política de firma, con el texto "Free code signing provided by SignPath.io, certificate by SignPath Foundation" | Falta: va en el `README` |
| Los atributos de nombre de producto del binario llevan el nombre del proyecto | Cumple: `TekiumCommander` (ADR 0030) |

SignPath revisa la reputación del proyecto antes de aceptarlo y no está obligado a aceptarlo. **El editor que muestra
Windows será "SignPath Foundation"**, no Tekium: es el precio de que sea gratis.

### 2. Dos rondas de firma, porque SignPath firma artefactos de GitHub y `vpk` firma durante el empaque

Velopack dice que la firma la tiene que hacer `vpk` "because the Velopack binaries (such as Update and Setup) need to be
signed at different points in the package build process". SignPath, en cambio, firma un artefacto subido con
`actions/upload-artifact` y lo devuelve firmado en otro paso del workflow: no puede quedar como un comando dentro de
`--signTemplate`.

Lo compatible son cuatro pasos por release, con las dos arquitecturas juntas:

1. **Recolectar.** `build.sh` hace `vpk pack` con una `--signTemplate` que solo copia cada archivo que recibiría la
   firma a `artifacts/windows/<arch>/to-sign/`, con su SHA-256 en el nombre, sin firmar nada. Así ya lo probé: `vpk`
   entrega 251 archivos por arquitectura, entre ellos `TekiumCommander.exe`, el stub, `Squirrel.exe` (el
   actualizador) y todas las DLL.
2. **Ronda 1 en SignPath.** El workflow sube `to-sign/` de las dos arquitecturas como un artefacto, llama a
   `signpath/github-action-submit-signing-request` y baja lo firmado.
3. **Empacar de verdad.** `vpk pack` otra vez, ahora con una `--signTemplate` que reemplaza cada archivo por la copia
   firmada que corresponde a su SHA-256. Si un archivo no tiene copia firmada, la plantilla falla y el job también: no
   sale un paquete firmado a medias.
4. **Ronda 2 en SignPath:** `Setup.exe` de cada arquitectura. No se puede firmar en la ronda 1 porque lleva adentro el
   paquete del paso 3. Firmar `Setup.exe` al final es lo mismo que hace `vpk` cuando firma él.

Son dos aprobaciones manuales por release. Sin las variables de SignPath, `build.sh` empaca una sola vez, sin firmar,
igual que hoy.

**Por verificar al implementar:**

- Que los dos `vpk pack` den los mismos bytes para cada archivo a firmar. El stub se parchea con ícono y versión, y
  tiene que salir idéntico las dos veces. Si no es así, este diseño no sirve.
- Que `Setup.exe` siga funcionando con una firma agregada después del empaque.
- Que SignPath acepte que un mismo artefacto traiga varios archivos sueltos (en un zip, como lo arma
  `upload-artifact`).
- Qué hacer con las DLL que ya vienen firmadas por Microsoft: `vpk` las deja como están cuando firma él, y aquí hay que
  excluirlas igual.
- Cuánto tarda cada ronda en volver, contando la aprobación: el plazo por defecto de la acción es de 600 s.

### 3. Aparte de la firma: reportar el falso positivo

Firmar no saca la detección que ya existe. Cada `Setup.exe` que Defender marque se envía a
<https://www.microsoft.com/en-us/wdsi/filesubmission> como *Software developer*. Es gratis y vale solo para ese hash,
así que se hace también después de firmar, mientras el certificado no tenga reputación. Es lo único que se puede hacer
mientras SignPath no acepte el proyecto.

## Consecuencias

- M6 en Windows queda cerrado en cuanto un `Setup.exe` firmado se instale en un Windows 11 real sin que Defender lo
  ponga en cuarentena. Que SmartScreen siga avisando al principio es lo esperado.
- El release de Windows tarda más y pide dos aprobaciones en SignPath. Los paquetes de macOS y Linux no cambian.
- El editor que se muestra es "SignPath Foundation".

## Alternativas descartadas

- **Azure Artifact Signing** (9,99 USD/mes): el usuario no quiere pagar por firmar. Además, los individuos solo
  califican en EE. UU. y Canadá. Técnicamente era lo más simple: `vpk` 1.3 lo hace solo, y con 1.2.161 se podía usar
  jsign por `--signTemplate`.
- **Certificado OV** (150–300 USD/año más el HSM) y **EV** (más de 400 USD/año, que desde 2024 tampoco da reputación
  inmediata): son de pago.
- **Microsoft Store:** registrarse es gratis desde 2025 y, con MSIX, Microsoft firma el paquete. Pero es otro empaque
  y otro canal de actualizaciones, ajeno a Velopack (ADR 0032). Para un EXE o MSI en la Store no verifiqué si el
  instalador tiene que llegar firmado. Puede sumarse como canal después de M6, pero no reemplaza al `Setup.exe` de
  GitHub.
- **Autofirmado:** solo sirve para pruebas. En la máquina de un usuario no sirve de nada.
- **No firmar y solo reportar falsos positivos:** es gratis, pero cada versión vuelve a empezar de cero.
