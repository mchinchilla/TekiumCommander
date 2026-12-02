# 0023 — Plugin SFTP

**Estado:** en curso · 2026-12-02 · M5

## Contexto

ADR 0021 eligió SSH.NET y fijó claves de host y credenciales. ADR 0022 dio al contrato rutas con servidor,
`Unavailable`, preguntas al usuario y cierre del módulo. Este ADR registra el plugin, por pasos:

1. empaquetado;
2. proveedor y sesiones;
3. claves de host y autenticación;
4. diálogos y aceptación.

**M5 no está cumplido hasta el paso 4.**

## 1. Empaquetado

- **`plugins/Tekium.Commander.Plugin.Sftp`**, con `SSH.NET` por CPM. Es el primer plugin con dependencias propias:
  `Renci.SshNet.dll` y `BouncyCastle.Cryptography.dll` viajan en su carpeta, sin copia del contrato.
- **`IsAotCompatible`** también aquí, aunque no es uno de los cuatro proyectos sin reflection: las dos bibliotecas no
  dan advertencias de recorte (ADR 0021), así que el analizador vigila nuestro código.
- **`Register` no toca tipos de SSH.NET.** Solo registra `sftp` como esquema remoto con puerto 22, y la biblioteca no
  se carga hasta la primera conexión.
- **Prueba con el `PluginHost` real** desde la carpeta del plugin:
  - antes de usarla, SSH.NET no está cargada;
  - al pedirla, se resuelve en el contexto del plugin y desde su carpeta, nunca en el contexto por defecto;
  - al descargar, el contexto se recolecta y el esquema remoto desaparece.
- **Arranque** (publicación Release, carpeta personal, alternando con y sin el plugin):
  - el primer frame no cambia (308–330 ms en los dos casos);
  - cargar los plugins, después del primer frame, sigue en unos 10 ms.

## 2. Proveedor y sesiones

- **`SftpFileSystem`**, escribible, sin papelera: un servidor no tiene.
- **Una conexión por servidor (`SftpSessions`), compartida por todas las llamadas:**
  - un solo intento de conexión a la vez: lo que llega mientras conecta espera ese intento, así un panel y una copia
    no piden dos veces la misma contraseña;
  - quien se cansa de esperar deja de esperar, pero el intento sigue para los demás. Solo el cierre del módulo lo
    cancela;
  - un intento fallido no se guarda: la llamada siguiente vuelve a intentar;
  - una conexión caída se reemplaza en la llamada siguiente, nunca a mitad de una. Una escritura no se reintenta:
    devuelve `Unavailable(ConnectionLost)` y el motor se detiene (ADR 0022).
- **Conectar queda detrás de un `SftpConnector`.** Las pruebas usan uno que entra con la contraseña de prueba y confía
  solo en la huella exacta del servidor. El conector real, con `known_hosts`, preguntas y agente, es el paso 3. Hasta
  entonces el módulo no registra el proveedor.
- **Enlaces (ver el hallazgo de ADR 0021):**
  - `SftpEntry` mira una ruta sin seguir el último enlace. Si `realpath` da la misma ruta, no hay enlaces (2 viajes:
    `realpath` y `lstat`). Si no, compara con `realpath` de la carpeta: si coinciden, el enlace estaba más arriba (1
    viaje más). Solo si la hoja misma es un enlace se lista la carpeta para ver el enlace.
  - Borrar, mover y reemplazar un enlace usan su entrada listada; por ruta solo se actúa cuando no es un enlace.
  - **Queda una carrera:** si alguien cambia un archivo por un enlace entre la consulta y el borrado, SSH.NET actuaría
    sobre el destino. Reemplazar con un enlace en un extremo no es atómico (se borra y luego se mueve).
- **SFTP v3 responde "failure" a casi todo.** Se pregunta al servidor qué quiso decir:
  - si el nombre existe, es `AlreadyExists`;
  - si es una carpeta con entradas, es `NotEmpty`;
  - un renombrado fallido sin destino ocupado es `CrossDevice`, y el motor copia.
- **Comportamientos de OpenSSH:**
  - listar un archivo dice "no such file": se pregunta y se devuelve `NotADirectory`;
  - abre una carpeta para leer sin quejarse: se comprueba antes;
  - no distingue disco lleno, así que no hay `NoSpace`.
- **Tiempos y modo:** los tiempos van en segundos enteros. El modo se aplica bit a bit, porque SSH.NET no da el valor
  entero. No hay identidad de archivo.
- **Excepciones esperadas:** `SftpFailure` es el único lugar que dice cuáles son (invariante 3), y cualquier otra se
  propaga. Los tipos salen de provocar cada fallo contra el servidor.
- **Invariante 4:** SSH.NET crea un objeto por entrada al listar, y eso no se puede evitar. Nuestro listado sigue
  empaquetado. 10 000 entradas tardan unos 100 ms (loopback, build Debug, carpeta recién creada en el contenedor:
  el mejor caso, sin latencia de red).
- **Servidor de pruebas** (`tests/Tekium.Commander.Testing/SshServer`):
  - OpenSSH en Alpine, imagen nativa, en un puerto aleatorio de 127.0.0.1;
  - una clave de host generada por servidor, para que la huella sea conocida;
  - sin Docker, las pruebas se omiten.
- **Pruebas:**
  - El contrato de proveedores corre también contra el servidor: 14 pruebas. Las de papelera pasaron a
    `TrashProviderContract`, que solo heredan el disco local y el de memoria.
  - Tres pruebas nuevas del contrato, para todos los proveedores:
    - borrar un enlace a un archivo conserva el archivo;
    - renombrar un enlace mueve el enlace;
    - reemplazar sobre un enlace reemplaza el enlace.
  - Sesiones (7):
    - un solo intento por servidor;
    - un intento fallido no se guarda;
    - quien se cansa no corta a los demás;
    - el cierre corta un intento en curso;
    - un listado corre mientras una copia escribe en la misma conexión;
    - matar el servidor a mitad de una copia de 64 MB da `ConnectionLost` enseguida, y la llamada siguiente da
      `Unreachable`;
    - el listado de 10 000 entradas.
- **Verificado en rojo, una mutación cada uno y con el build limpio:**
  - borrar un enlace por ruta;
  - renombrar un enlace por ruta;
  - reemplazar sin mirar enlaces;
  - fiarse de `realpath` en el sondeo;
  - sin intento único;
  - guardar los intentos fallidos;
  - conectar con el token de quien llama;
  - cerrar sin cancelar.
- **Corregido en las propias pruebas:** dos mutaciones colgaban la corrida en vez de fallar, porque un fallo dejaba
  un intento sin terminar. Las pruebas terminan el intento antes de comprobar nada, y toda espera tiene límite.
