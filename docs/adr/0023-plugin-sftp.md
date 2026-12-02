# 0023 — Plugin SFTP

**Estado:** en curso · 2026-12-02 · M5

## Contexto

ADR 0021 eligió SSH.NET y fijó claves de host y credenciales. ADR 0022 dio al contrato rutas con servidor,
`Unavailable`, preguntas al usuario y cierre del módulo. Este ADR registra el plugin, por pasos:

1. empaquetado;
2. proveedor y sesiones;
3. claves de host y autenticación (3a), y el cliente de ssh-agent (3b);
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
- **Límites, puestos por las sesiones al aceptar una conexión** (así ningún conector puede olvidarlos):
  - 30 s por petición sin respuesta;
  - keep-alive cada 15 s.
  - Una petición que pierde la conexión la descarta enseguida: las demás fallan al momento en vez de esperar cada una
    su límite, y la llamada siguiente conecta de nuevo. El cierre se hace fuera del tiempo de quien llama.
- **Escritura con nombre temporal:**
  - un archivo se escribe como `.tekium-<id>.part` en su carpeta y toma su nombre solo al confirmarse: tiempo, modo,
    cierre y renombrado sin reemplazo;
  - una copia cortada no deja nunca un archivo truncado con el nombre real y más nuevo que su origen, que un
    "sobrescribir si es más antiguo" posterior conservaría;
  - si se descarta sin confirmar, se borra el temporal;
  - con la conexión caída, el temporal queda: oculto y con nombre nuestro;
  - un error al cerrar el archivo se informa, no se traga.
- **Conectar queda detrás de un `SftpConnector`.** Las pruebas usan uno que entra con la contraseña de prueba y confía
  solo en la huella exacta del servidor. El conector real, con `known_hosts`, preguntas y agente, es el paso 3. Hasta
  entonces el módulo no registra el proveedor.
- **Enlaces (ver el hallazgo de ADR 0021):**
  - `SftpEntry` mira una ruta sin seguir el último enlace:
    - si `realpath` da la misma ruta, no hay enlaces (2 viajes: `realpath` y `lstat`);
    - si no, compara con `realpath` de la carpeta: si coinciden, el enlace estaba más arriba (1 viaje más);
    - si la hoja misma es un enlace, **o no existe**, lista la carpeta. Un enlace sin destino no se distingue de otra
      forma: el `realpath` de OpenSSH lo convierte en su destino ausente, y toda llamada de SSH.NET (también
      `Exists`) resuelve antes.
  - Borrar y mover actúan **siempre** sobre la entrada que dio la consulta, nunca por ruta: el servidor quita o
    renombra ese nombre sin resolver nada. Si alguien cambia un archivo por un enlace entre medio, se toca el enlace,
    no su destino.
  - **Queda una carrera menor:** el reemplazo atómico (renombrado POSIX) solo existe por ruta. Se usa cuando ningún
    extremo es un enlace; un cambio en ese instante actuaría sobre el destino. Con un enlace en un extremo, reemplazar
    no es atómico: se borra y luego se mueve.
  - Crear un archivo usa la comprobación barata (`Exists`, que no ve enlaces sin destino) para no listar la carpeta
    por cada archivo. Un enlace sin destino en ese nombre lo rechaza el renombrado del commit, que nunca reemplaza.
- **SFTP v3 responde "failure" a casi todo.** Se pregunta al servidor qué quiso decir:
  - si el nombre existe, es `AlreadyExists`;
  - si es una carpeta con entradas, es `NotEmpty`;
  - un renombrado fallido sin destino ocupado es `CrossDevice`, y el motor copia. Probado con otro sistema de
    archivos (tmpfs) dentro del servidor.
- **Comportamientos de OpenSSH:**
  - listar un archivo dice "no such file": se pregunta y se devuelve `NotADirectory`;
  - abre una carpeta para leer sin quejarse: se comprueba antes;
  - no distingue disco lleno, así que no hay `NoSpace`.
- **Tiempos y modo:** los tiempos van en segundos enteros. El modo se aplica bit a bit, porque SSH.NET no da el valor
  entero. No hay identidad de archivo.
- **Excepciones esperadas:** `SftpFailure` es el único lugar que dice cuáles son (invariante 3), y cualquier otra se
  propaga. Los tipos salen de provocar cada fallo contra el servidor:
  - se mató el servidor durante un listado, una lectura y una escritura, en varios momentos;
  - una vez apareció `InvalidOperationException` ("the session is not open"), al enviar una petición justo cuando cae
    la conexión. Se acepta solo si el cliente ya no está conectado. La carrera no se reproduce a voluntad, así que
    ninguna prueba la fija.
- **Invariante 4:** SSH.NET crea un objeto por entrada al listar, y eso no se puede evitar. Nuestro listado sigue
  empaquetado. 10 000 entradas tardan unos 100 ms (loopback, build Debug, carpeta recién creada en el contenedor:
  el mejor caso, sin latencia de red).
- **Servidor de pruebas** (`tests/Tekium.Commander.Testing/SshServer`):
  - OpenSSH en Alpine, imagen nativa, en un puerto aleatorio de 127.0.0.1;
  - una clave de host generada por servidor, para que la huella sea conocida;
  - un tmpfs en `/mnt/far`, otro sistema de archivos dentro del servidor;
  - `sshd` se detiene solo a la hora, para que un contenedor que deja una corrida colgada no quede vivo;
  - sin Docker, las pruebas se omiten. Comprobado con Docker fuera del `PATH`: 32 omitidas y 4 que no lo necesitan,
    en verde.
- **Pruebas:**
  - El contrato de proveedores corre también contra el servidor: 15 pruebas. Las de papelera pasaron a
    `TrashProviderContract`, que solo heredan el disco local y el de memoria.
  - Pruebas nuevas del contrato, para todos los proveedores:
    - borrar un enlace a un archivo conserva el archivo;
    - renombrar un enlace mueve el enlace;
    - reemplazar sobre un enlace reemplaza el enlace;
    - un enlace sin destino se ve, se lista y se borra como enlace.
  - Motor entre el disco y el servidor (6):
    - subir y deshacer deja el servidor como estaba, con un origen de hora fraccionaria;
    - bajar conserva el contenido y la hora al segundo;
    - mover dentro del servidor renombra, y deshacer lo devuelve;
    - mover a otro sistema de archivos del servidor copia, y deshacer lo devuelve;
    - sobrescribir reemplaza el contenido y no deja temporales;
    - borrar una carpeta la quita entera, sin seguir un enlace a `/etc`.
  - Sesiones (17):
    - un solo intento por servidor;
    - un intento fallido no se guarda;
    - quien se cansa no corta a los demás;
    - el cierre corta un intento en curso;
    - un listado corre mientras una copia escribe en la misma conexión;
    - matar el servidor a mitad de una copia de 64 MB da `ConnectionLost` enseguida, y la llamada siguiente da
      `Unreachable`;
    - un servidor congelado (`docker pause`):
      - termina la copia en 13,3 s o en 16,3 s, con un límite de 3 s y un conector de 10 s. Es bimodal: a veces
        espera un límite de 3 s más. Pasa igual con y sin `Disconnect` al soltar la conexión, así que no es eso. La
        causa no está investigada; la sospecha es dónde cae la pausa respecto de las escrituras en curso. La prueba
        admite 18 s;
      - la conexión se descarta y la limpieza conecta de nuevo;
      - no queda nada con el nombre real;
    - cancelar durante el congelamiento corta la llamada enseguida;
    - matar el servidor durante un listado, una lectura o una escritura (7 momentos) da un resultado, nunca una
      excepción;
    - una escritura no confirmada no deja nada;
    - el listado de 10 000 entradas.
- **Verificado en rojo, una mutación cada uno y con el build limpio:**
  - borrar un enlace por ruta;
  - renombrar un enlace por ruta;
  - reemplazar sin mirar enlaces;
  - fiarse de `realpath` en el sondeo;
  - no listar la carpeta cuando una ruta falta;
  - escribir con el nombre real en vez del temporal;
  - no descartar una conexión perdida;
  - no adivinar `CrossDevice`;
  - sin intento único;
  - guardar los intentos fallidos;
  - conectar con el token de quien llama;
  - cerrar sin cancelar.
- **No verificado en rojo:** aceptar "the session is not open" (no se reproduce a voluntad).
- **Pendiente para dar M5 por cumplido:**
  - todas las mediciones son sin latencia, y el costo aquí son los viajes de ida y vuelta;
  - el listado consulta cada enlace, uno por uno;
  - con unos 50 ms de retardo, medir un listado de 10 000 entradas, una carpeta de 1 000 enlaces, una copia de 100
    archivos pequeños, y 1 GB de subida y de bajada contra el `sftp` de OpenSSH.
- **Corregido en las propias pruebas:** dos mutaciones colgaban la corrida en vez de fallar, porque un fallo dejaba
  un intento sin terminar. Las pruebas terminan el intento antes de comprobar nada, y toda espera tiene límite.

## 3a. Claves de host y autenticación

- **`known_hosts` (`KnownHosts`):** se lee como lo lee OpenSSH (sshd(8), SSH_KNOWN_HOSTS FILE FORMAT):
  - nombres simples, `[host]:puerto`, con hash (`|1|sal|hash`, HMAC-SHA1), listas con comas, comodines `*` y `?`, y
    negación con `!`, que descarta la línea aunque otro patrón coincida;
  - `@revoked` se respeta;
  - `@cert-authority` se ignora: firma certificados, que no se admiten, y nunca se toma como clave del host;
  - una línea ilegible se salta.
- **`HostKeyStore`:**
  - lee `~/.ssh/known_hosts` y `known_hosts2` sin escribirlos nunca, y nuestro propio `known_hosts` en la carpeta del
    módulo;
  - se relee en cada conexión, así que una edición a mano cuenta enseguida;
  - lo aceptado se escribe entero en un temporal con modo 600 y se renombra encima;
  - si un archivo existe pero no se puede leer, no se confía en nada ni se pregunta nada (se informa como clave
    rechazada): ese archivo podría tener justo la clave que rechazaría al servidor.
- **Veredicto:**
  - confiable si es una de las claves conocidas;
  - **cambiada** si hay claves conocidas y la ofrecida no está entre ellas, sea del tipo que sea: se rechaza sin
    preguntar;
  - **revocada:** se rechaza sin preguntar;
  - **desconocida:** se pregunta.
- **Solo se negocian los tipos conocidos.** Si se conoce solo la clave RSA de un servidor que también tiene ed25519,
  se le piden solo algoritmos RSA. Así otro tipo nunca parece una clave cambiada. Si el servidor no tiene ninguno de
  los tipos conocidos, la negociación falla y es una clave cambiada.
- **Nunca se deja un handshake abierto detrás de una pregunta.** SSH.NET pregunta por la clave y pide credenciales de
  forma síncrona dentro del handshake, y la respuesta del usuario es asíncrona. Por eso:
  - el intento que necesita una respuesta termina;
  - se hace la pregunta;
  - el intento siguiente lleva la respuesta, y acepta exactamente la clave que el usuario vio.
- **El manejador de `HostKeyReceived` está siempre puesto.** El valor por omisión de SSH.NET confía en todo.
- **Credenciales:**
  - claves en `~/.ssh` (`id_ed25519`, `id_ecdsa`, `id_rsa`); la frase de paso de una clave cifrada se pide una vez;
  - si no basta, se pide la contraseña;
  - una contraseña equivocada se vuelve a pedir, hasta 3 veces;
  - todo queda en memoria mientras viva el módulo (ADR 0021): reconectar tras una caída no pregunta nada.
- **Keyboard-interactive, dentro de M5:** se responde con la contraseña, porque muchos servidores solo piden
  contraseñas así. Otras preguntas del servidor, como un código de un solo uso, quedan **fuera de M5**: fallan como
  autenticación fallida. `SecretKind.ServerPrompt` existe en el contrato para cuando lleguen.
- **El módulo:**
  - registra el proveedor con el conector real;
  - `TEKIUM_SSH_HOME` cambia la carpeta de OpenSSH que lee. Sirve a las pruebas, que nunca tocan la del usuario;
  - al cerrarse, cierra cada conexión (`Disconnect` y luego `Dispose`);
  - registrar sigue sin cargar SSH.NET.
- **Pruebas:**
  - `known_hosts`: 23;
  - conector contra el servidor (13), con archivos en una carpeta temporal:
    - una clave desconocida se pregunta con su huella, se guarda solo en nuestro archivo (modo 600, el de OpenSSH
      intacto) y no se vuelve a preguntar;
    - aceptada solo para esta sesión, no se escribe;
    - rechazada, no conecta ni pregunta más;
    - otra clave, una revocada, o un tipo que el servidor no tiene: se rechaza sin preguntar;
    - conocida solo como RSA: conecta sin preguntar por la clave;
    - una contraseña equivocada se vuelve a pedir, y la buena sirve para reconectar sin preguntar;
    - una contraseña rechazada falla la autenticación;
    - una pregunta cancelada cancela;
    - con un archivo de clave, se entra sin contraseña; uno cifrado pide su frase una sola vez;
    - un puerto cerrado es inalcanzable y no pregunta nada;
  - el plugin, cargado por el `PluginHost` real, conectado al servidor, listado y descargado: su contexto se
    recolecta.
- **Verificado en rojo, una mutación cada uno y con el build limpio:**
  - dejar la confianza al valor por omisión de SSH.NET (fallan 5 pruebas);
  - no restringir los tipos;
  - no guardar la clave aceptada;
  - preguntar por una clave cambiada;
  - olvidar la contraseña entre conexiones;
  - un módulo que no cierra sus conexiones: su contexto no se recolecta. El analizador también lo rechaza (CA2213).
- **Solo se acepta la clave que el usuario vio** (prueba con el servidor cambiando de clave mientras la pregunta está
  abierta, por ejemplo alguien que se mete en medio):
  - si eligió recordarla, la clave vista ya está guardada y la nueva es una clave cambiada: se rechaza sin preguntar;
  - si confió solo esta vez, la nueva es otra pregunta.
  - Guardar antes de que el reintento conecte es a propósito: la clave guardada es la que el usuario verificó.
  - Verificado en rojo: aceptar cualquier clave tras un sí hace fallar los dos casos.
- **Cerrar:**
  - `Dispose` va en un `finally`: un `Disconnect` que falla igual libera el cliente;
  - con un servidor congelado, cerrar tarda ~1,06 s (SSH.NET espera la despedida). Por eso las conexiones se cierran
    todas a la vez y no una tras otra; esto último no tiene prueba propia;
  - `DisposeAsync` dos veces era un error (`ObjectDisposedException`), encontrado por esta prueba. Ahora la segunda
    vez no hace nada.
- **Secretos:** ninguno llega a una traza; el plugin no escribe trazas. `SecretGiven` imprime solo su nombre: un
  record imprime sus miembros, y el secreto terminaría en un mensaje de prueba o en un log. Tiene prueba, verificada en
  rojo.
- **Corregido de ADR 0021:** cerrar sin `Disconnect`, solo con `Dispose`, también deja recolectar el contexto en
  esta prueba. Se mantiene `Disconnect`, que no cuesta nada, pero la prueba no distingue los dos casos.

## 4a. Diálogos de los módulos

- **Ventana:** `WindowPrompts` responde también a `IUserPrompts`.
  - Se pregunta desde cualquier hilo y se muestra en el de la UI.
  - Usa la misma cola que las preguntas de las operaciones: una pregunta de un módulo espera a la que está en pantalla.
  - La ventana se conecta al relé (`PromptRelay`) al mostrarse y se desconecta al cerrarse. Sin ventana, las
    preguntas se rechazan.
- **Clave de host desconocida:**
  - muestra el servidor, el algoritmo y la huella, cada uno como dato y sin traducir;
  - **Enter y Esc rechazan:** confiar ("esta vez" o "confiar y recordar") siempre es un clic deliberado, como OpenSSH
    exige escribir "yes".
- **Contraseña y frase de paso:**
  - entrada enmascarada, nunca rellenada de antemano y que no se puede copiar;
  - Esc rechaza;
  - una pregunta cancelada se cierra y responde `Cancelled`, no `Declined`.
- **Preguntas del propio servidor (para después de M5):** su texto no es de confianza. Se muestra aparte, como
  palabras del servidor, y cada carácter de control o de formato (una secuencia de terminal, un salto de línea que
  finge otra línea, un cambio de dirección que reordena lo leído) se vuelve un espacio.
- **Pruebas (11, con los diálogos reales):** cada una de las reglas anteriores, más la ventana principal respondiendo
  mientras se muestra y rechazando ya cerrada.
- **Verificado en rojo, una mutación cada uno:**
  - confiar como opción por omisión;
  - no enmascarar;
  - no limpiar el texto del servidor;
  - informar una cancelación como rechazo;
  - una ventana que no se conecta al relé;
  - una ventana que no se desconecta.

## Pendiente para el paso 4

- **Aceptación de punta a punta:** navegar a `sftp://…` en un panel, con el plugin real, el relé, el diálogo real y el
  servidor. Debe comprobar dos cosas:
  - la ventana sigue respondiendo mientras se conecta. Aún no se sabe si alguna parte síncrona (leer `known_hosts`,
    cargar claves, el handshake) corre en el hilo de la UI antes del primer `await`;
  - qué pasa con una pregunta abierta si el usuario sale del panel.
- **Contraseña equivocada:** hoy se vuelve a pedir con el mismo diálogo, sin decir que la anterior falló.
  `SecretQuestion` no lleva esa señal. Agregarla es un cambio menor del contrato; se decide en el paso 4.
