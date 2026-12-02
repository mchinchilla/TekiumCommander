# 0021 — SFTP: biblioteca, claves de host y credenciales

**Estado:** aceptada · 2026-12-02 · M5, antes del código

## Contexto

M5 se cumple cuando se copia entre local y remoto con la misma cola. Antes de tocar el contrato hacía falta decidir
con qué se habla SSH, en qué servidores se confía, qué se guarda de las credenciales del usuario, y si un plugin
remoto se puede descargar sin fugas como el de archivos comprimidos (ADR 0020).

## Decisión

- **SSH.NET 2026.0.0** (MIT). Trae una sola dependencia, BouncyCastle.Cryptography 2.7.0.
  - Una publicación recortada (`PublishTrimmed`, `TrimmerSingleWarn=false`) que lista y escribe por SFTP da **cero**
    advertencias IL en las dos bibliotecas.
  - Escribir SSH propio sería inseguro y desproporcionado; libssh2 obligaría a empaquetar un binario nativo por SO y
    arquitectura.
  - Vive en el plugin, fuera de los proyectos sin reflection.
- **Lo que SSH.NET no trae** (verificado en su API pública): ssh-agent, lectura de `known_hosts` y `~/.ssh/config`.
  Sí trae contraseña, keyboard-interactive, archivos de clave privada, el evento `HostKeyReceived` (huella SHA-256,
  algoritmo, clave) y `ConnectAsync` cancelable.
- **Cliente de ssh-agent propio, en M5.** El protocolo del agente va por socket Unix (`SSH_AUTH_SOCK`, macOS y Linux)
  o por la tubería con nombre de OpenSSH (Windows), y se conecta a SSH.NET con su `HostAlgorithm` público: la clave
  nunca sale del agente. Se prueba contra un `ssh-agent` real.
- **Claves de host:**
  - Se confía en lo que ya está en `~/.ssh/known_hosts` del usuario, incluidas las entradas con hash, y se respeta
    `@revoked`.
  - Lo que el usuario acepta se guarda en un archivo propio de TekiumCommander. Los archivos de OpenSSH no se
    modifican nunca.
  - Si para un host hay alguna clave conocida y la ofrecida no está entre ellas, es una **clave cambiada** y se
    rechaza sin preguntar. Un tipo de clave distinto no rebaja eso a "host desconocido".
  - Un host desconocido se pregunta mostrando la huella.
- **Contraseñas y frases de paso solo en memoria:** se piden una vez por sesión y se olvidan al cerrar la app. Nada
  se guarda en disco. El llavero del SO puede venir con M6, cuando la app esté firmada e instalada.
- **Descarga:** un cliente SSH.NET conectado retiene el contexto del plugin, porque su hilo receptor ejecuta código
  del plugin. El contrato 0.5 lleva un **cierre del módulo** que el host espera antes de descargar el contexto: cierra
  las sesiones y detiene los temporizadores de inactividad.

## Evidencia (spikes, 2026-12-02)

- Disponible: API pública de SSH.NET 2026.0.0 inspeccionada; agente, `known_hosts` y config no están.
  `HostAlgorithm` es abstracta y pública, con `Data` y `Sign`, que es lo que necesita un firmante por agente.
- Descarga: SSH.NET cargado en un contexto colectible contra un servidor OpenSSH en Docker (conectar, listar,
  escribir un archivo).
  - Con `Disconnect` y `Dispose` antes de descargar, el contexto se recolecta en 5 de 5 corridas.
  - Sin ellos, no se recolecta.

## Consecuencias

- Contrato 0.5, en su propio ADR:
  - `VfsPath` con autoridad (`usuario@host:puerto`), normalizada en un solo lugar, nunca con contraseña.
  - Un resultado nuevo para "inalcanzable, autenticación fallida, clave rechazada, desconectado".
  - Un puerto tipado para que el plugin pida a la interfaz contraseña, frase de paso o confianza en una clave:
    cancelable, con "rechazado" distinto de "cancelado", y una sola pregunta por host aunque lo pidan dos paneles y
    una operación.
  - El cierre del módulo.
- Las pruebas usan un servidor OpenSSH real en Docker, con rutas de claves y `known_hosts` inyectables: nunca leen
  ni escriben el `~/.ssh` real. Sin Docker se omiten y la aceptación de M5 **no** se da por cumplida.
- El motor decide renombrar en lugar de copiar y borrar cuando origen y destino son el mismo proveedor
  (`ReferenceEquals`). Con un proveedor `sftp` para muchos hosts eso deja de bastar: hay que comparar también la
  autoridad.
- `LeaveUnservedAsync` solo saca paneles de archivos comprimidos. Un panel en `sftp://` necesita otro destino al
  descargar.

## Hallazgo posterior (ADR 0023)

SSH.NET resuelve con `realpath` del servidor **toda ruta** que recibe, y `realpath` sigue enlaces. Probado contra
OpenSSH:

- `DeleteFile` sobre un enlace a un archivo **borra el archivo** y deja el enlace;
- `RenameFile` sobre un enlace mueve el archivo al que apunta;
- el reemplazo POSIX sobre un enlace reemplaza el archivo al que apunta.

La elección de la biblioteca se mantiene: borrar o mover la **entrada listada** de un enlace (`ISftpFile.Delete`,
`MoveTo`) actúa sobre el enlace mismo. El proveedor averigua primero si la ruta es un enlace y solo actúa por ruta
cuando no lo es (ADR 0023, paso 2).

Además, `HostKeyReceived` deja `CanTrust` en `true` por omisión: un cliente sin manejador confía en cualquier clave.
