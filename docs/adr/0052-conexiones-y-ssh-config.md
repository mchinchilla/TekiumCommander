# 0052 — Conexiones guardadas y `~/.ssh/config`

**Estado:** aceptada · 2026-12-06 · M6

## Contexto

Hasta ahora, una conexión SFTP solo se abría escribiendo `sftp://usuario@servidor:puerto/ruta` en la barra de ruta.
No había forma de guardar servidores, la barra de herramientas no tenía botón para eso y `~/.ssh/config` no se leía:
un alias como `sftp://trabajo/` no se resolvía, y una `IdentityFile` configurada para un servidor no se usaba.

El usuario lo pidió así: un gestor de conexiones con botón en la barra y lectura de `~/.ssh/config`.

## Decisión

### 1. La ventana de conexiones (app, sin contrato nuevo)

- **Se abre con Ctrl+F (⌘F en macOS), como en Total Commander, o con el botón Conexiones** de la barra de
  herramientas, en el grupo de navegación.
  - El botón es nuevo en `ToolbarButtons`. Gracias a la lista `offered` del ADR 0044, aparece también para quien ya
    tenía la barra configurada.
  - La barra está oculta por omisión (ADR 0033), así que el atajo es la entrada principal.
- **Servidores guardados:**
  - van en `settings.json` como `connections`: un nombre y una ubicación, en el mismo formato que las pestañas
    (`LocationDocument`, ADR 0041);
  - cada entrada se valida por separado: una mala se descarta y el resto se conserva;
  - una ubicación debe tener servidor y no estar dentro de un archivo comprimido;
  - hasta 256 servidores; nombres de hasta 128 caracteres.
- **Nunca se guarda una contraseña.**
  - No hay campo para ella.
  - El usuario no puede contener `:` ni `/`, para que no se cuele una.
  - Las contraseñas siguen el ADR 0021: se piden al conectar y viven en memoria hasta cerrar la app.
- **El formulario:**
  - campos: nombre, protocolo, servidor, puerto, usuario y carpeta;
  - el protocolo es la lista de esquemas remotos cargados en ese momento, y solo se muestra si hay más de uno;
  - las reglas son las de una dirección escrita (ADR 0022): usuario vacío es el usuario local, puerto vacío es el del
    protocolo y carpeta vacía es `/`;
  - la lógica está en `Core` (`ConnectionAddress`), con pruebas primero;
  - cada error se explica en palabras, con una clave del catálogo para cada caso.
- **Conectar:**
  - cierra la ventana y abre el servidor en el panel activo, con `LoadAsync`, igual que una dirección escrita;
  - si algo falla (servidor inalcanzable, clave rechazada), se informa en el panel, como siempre;
  - doble clic en un servidor conecta tal como está guardado.
- **La app no sabe de SFTP** (invariante 5). Los protocolos y sus puertos salen del `ModuleCatalog`. Si no hay ningún
  esquema remoto cargado, la ventana lo dice y no deja conectar.

### 2. Contrato 0.15: servidores que ofrece un módulo

- **`IModuleRegistry.AddConnectionSource(IConnectionSource)`.** Una fuente tiene un `Origin` y un
  `ListAsync`:
  - el `Origin` es una ruta como `~/.ssh/config`, que no se traduce (invariante 11);
  - `ListAsync` devuelve la union `ConnectionListResult(ConnectionsListed, ConnectionsUnreadable, Cancelled)`.
- **Se pregunta cada vez que se abre la ventana.** Así, una edición del archivo aparece sin reiniciar.
- **Las fuentes conviven:** cada una se muestra bajo «De {0}», y se van con su módulo al descargarlo.
- **La app copia lo que recibe** a sus propios `ConnectionItem` (nombre y `VfsPath`) y no conserva nada del módulo:
  - por eso descargar el plugin lo libera;
  - una prueba carga el plugin real, lista, descarga y verifica que el contexto se recolecta (ADR 0051 §5).
- **Lo que ofrece un módulo es dato:** se valida igual que una dirección escrita.
  - Una ubicación sin servidor, de un esquema no cargado o sin nombre se descarta.
  - Se muestran hasta 512 servidores.
- **Un servidor ofrecido se puede guardar:** al elegirlo se llena el formulario, y Guardar lo agrega a los propios.

### 3. Cómo lee `~/.ssh/config` el plugin SFTP

Lo que hace `SshConfig` se comprobó antes con `ssh -G -F <archivo> <host>` sobre el mismo archivo que usan las
pruebas.

- **Patrones de `Host`:** `*`, `?` y `!`. Un patrón negado que coincide descarta el bloque. Los patrones se comparan
  con **el nombre tal como se da, nunca con `HostName`**: `Host *.example.org` no aplica al alias `web` aunque su
  `HostName` sea `web.example.org`. Así lo hace `ssh -G`.
- **Primer valor gana** en cada palabra clave, salvo `IdentityFile`, que se acumula.
- **Formato:** palabras clave sin distinguir mayúsculas, `clave=valor` y valores entre comillas. Un `#` fuera de
  comillas abre un comentario hasta el fin de la línea: `Host web # trabajo` nombra solo a `web`.
- **Palabras clave que se usan:**
  - `HostName`, `User` y `Port`;
  - `IdentityFile` e `IdentitiesOnly`;
  - si aplica un `ProxyJump` o `ProxyCommand`.
  - Las demás se ignoran.
- **`Include`:**
  - una ruta relativa se busca en la carpeta de OpenSSH, como hace `ssh` con la configuración del usuario;
  - admite `*` y `?` en el nombre del archivo, con los resultados ordenados;
  - se anida hasta 16 niveles, el mismo límite de OpenSSH; un archivo que se incluye a sí mismo se detiene ahí;
  - las líneas incluidas empiezan bajo el bloque que las incluye;
  - **un `Include` bajo un `Host` es condicional:** los bloques del archivo incluido aplican solo donde aplica ese
    `Host`. Con `Include` bajo `Host *.example.org`, un `Host incluido` dentro no aplica a `incluido`, porque
    `incluido` no coincide con `*.example.org`. Así lo resuelve `ssh -G`, y una prueba lo verifica.
- **Expansión:** `~` y los tokens `%h %r %p %u %d %%`. En `HostName` solo se expanden `%h` y `%%`, como OpenSSH.
- **`Match` no se evalúa:** sus líneas no aplican a ningún host. Evaluarlo bien exige `exec`, `canonical`, `final` y
  `localnetwork`, y una evaluación a medias aplicaría opciones donde `ssh` no lo haría.
- **Solo lectura:** el archivo nunca se escribe. Se lee solo de la carpeta de OpenSSH; con `TEKIUM_SSH_HOME`, de la
  carpeta que esa variable indica, y `~` pasa a ser la carpeta padre de esa. Así, ninguna prueba toca la configuración
  del usuario.
- **Cotas:** 1 MiB por archivo y 512 alias.
- **Si no se puede leer** (permiso denegado, demasiado grande), la ventana lo dice bajo su encabezado y la conexión
  usa los valores por omisión, como antes de esta decisión. Si el archivo no existe, simplemente no hay configuración.

### 4. Qué ofrece y qué usa al conectar

- **Se ofrecen los alias concretos:** sin comodines, sin negación y sin espacios, y solo si su propio bloque les
  aplica. No se ofrece un nombre bajo `Match`, ni uno incluido bajo un `Host` que no coincide con él. Cada uno se resuelve como lo haría
  `ssh -G` y se ofrece como `sftp://User@HostName:Port/`, con el alias como nombre.
- **Un host con `ProxyJump` o `ProxyCommand` no se ofrece.** Este plugin no sabe saltar por otro servidor, y
  ofrecerlo solo llevaría a un error.
- **Al conectar, el conector vuelve a leer la configuración:**
  - busca el alias que resuelve exactamente a ese usuario, servidor y puerto;
  - si no hay ninguno (una dirección escrita), usa el nombre del servidor, como `ssh usuario@servidor`.
- **Claves:**
  - si la configuración nombra `IdentityFile`, esas claves reemplazan a las de siempre (`id_ed25519`, `id_ecdsa`,
    `id_rsa`), como en OpenSSH;
  - con `IdentitiesOnly yes`, el agente ofrece solo las claves que nombra una `IdentityFile`, comparando su `.pub`, o
    el archivo mismo si es una clave pública. Así sigue entrando una clave cuya mitad privada vive solo en el agente
    (1Password, Secretive) y cuya `IdentityFile` es su `.pub`. Una prueba con un `ssh-agent` real lo verifica.
  - Una prueba contra el servidor OpenSSH real lo verifica: una clave con un nombre que OpenSSH nunca probaría por su
    cuenta entra sin contraseña solo cuando la configuración la nombra.
- **La clave del servidor** se busca en `known_hosts` por el `HostName` real, que es lo que hace `ssh` sin
  `HostKeyAlias`.

## Lo que no hace

- **`sftp://alias/` escrito en la barra no se resuelve.** La barra completa el usuario y el puerto antes de que el
  plugin intervenga (ADR 0022), así que no se puede saber si se escribieron o no. Los alias se usan desde la ventana.
- **No se implementan:**
  - `Match`;
  - `ProxyJump` y `ProxyCommand`: esos hosts no se ofrecen;
  - `HostKeyAlias`: se pregunta por la clave del `HostName` real;
  - `CertificateFile`.
- **La carpeta inicial de un host ofrecido es `/`**, igual que en una dirección escrita sin ruta, no el directorio
  personal del usuario.

## Consecuencias

- **Contrato 0.15:** solo agrega cosas, así que los plugins compilados contra 0.14 siguen cargando.
- **Configuración:** `settings.json` tiene una clave nueva, `connections`, y la barra de herramientas un botón nuevo,
  `connections`.
- **Pruebas:**
  - Core: el formulario (18), la configuración guardada (9) y el botón nuevo en una barra ya configurada (1);
  - la ventana con el diálogo real y sus capturas (6);
  - el lector y su fuente (16), que reproducen lo que respondió `ssh -G`;
  - el servidor real (1), el agente real con `IdentitiesOnly` (1) y la descarga del plugin (1);
  - el botón de la barra, con su captura (1).
- **Cambio de comportamiento:** una `IdentityFile` de la configuración reemplaza las claves de siempre también al
  conectar a una dirección escrita, si su nombre coincide con un `Host`. Es lo que hace `ssh`.
