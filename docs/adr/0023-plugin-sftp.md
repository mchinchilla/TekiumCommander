# 0023 — Plugin SFTP

**Estado:** aceptada · 2026-12-02 · M5, cumplido

## Contexto

ADR 0021 eligió SSH.NET y fijó claves de host y credenciales. ADR 0022 dio al contrato rutas con servidor,
`Unavailable`, preguntas al usuario y cierre del módulo. Este ADR registra el plugin, por pasos:

1. empaquetado;
2. proveedor y sesiones;
3. claves de host y autenticación (3a), y el cliente de ssh-agent (3b);
4. diálogos y aceptación.

**M5 no está cumplido hasta el paso 4.** Cumplido el 2026-12-02 (§4 a §8 y ADR 0024).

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
    desde el ADR 0052, las `IdentityFile` de `~/.ssh/config` las reemplazan, y `IdentitiesOnly` deja fuera al agente;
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

## 3b. ssh-agent

- **Cliente propio** (`SshAgent`, draft-miller-ssh-agent), sobre el socket Unix de `SSH_AUTH_SOCK`:
  - mensajes 11–14 y 5 (fallo); las claves privadas nunca entran al proceso;
  - una conexión por pedido, con límite de tiempo: 5 s para listar, 30 s para firmar (un agente puede esperar a que
    el usuario confirme);
  - lo que responde el agente no es de confianza: largos verificados, máximo 256 KiB como el agente de OpenSSH, y una
    respuesta truncada, de más o desconocida es un caso de la union (`Malformed`), nunca una excepción;
  - una ruta que ningún socket Unix puede tener (más de 103 bytes en macOS, 107 en Linux) es "sin agente";
  - sin tipos de SSH.NET: el módulo lo construye al registrar, y registrar sigue sin cargar la biblioteca.
- **Tipos de clave:** ed25519, ECDSA (nistp256/384/521) y RSA. Los certificados y las claves de seguridad (`sk-`) se
  saltan: no hay pruebas para ellos.
- **RSA firma solo con `rsa-sha2-512`** (bandera `SSH_AGENT_RSA_SHA2_512`):
  - OpenSSH 8.8 y posteriores rechazan SHA-1;
  - un solo algoritmo por clave, como ofrece OpenSSH: una clave rechazada cuesta un fallo, no tres;
  - un servidor anterior a OpenSSH 7.2 (2016) no acepta así claves RSA del agente; los otros métodos siguen.
- **Un agente que no firma** (se niega, está bloqueado o no responde a tiempo):
  - SSH.NET llama a `Sign` de forma síncrona y nada captura una excepción suya, que terminaría toda la conexión;
  - por eso se envía una firma vacía **bien formada** (nombre del algoritmo y firma vacía): el servidor rechaza esa
    clave y se sigue con la siguiente credencial;
  - la clave no se le vuelve a pedir al agente en esa conexión;
  - si el agente firma con otro algoritmo que el pedido (ignoró la bandera), cuenta como que no firmó.
- **Orden y cupo de credenciales:**
  - primero las claves del agente, luego los archivos y por último la contraseña, como OpenSSH;
  - un archivo cuyo `.pub` es una clave que tiene el agente se le deja al agente: su frase nunca se pide;
  - los servidores cortan la conexión tras unos pocos fallos (MaxAuthTries, 6 por omisión). Por eso:
    - las claves van en tandas de 5 por intento, y la contraseña todavía cabe tras ellas;
    - una clave ya ofrecida no se vuelve a ofrecer en la misma conexión;
    - si quedan claves sin ofrecer, el siguiente intento las prueba antes de preguntar nada;
    - con un límite más bajo, el servidor corta durante el inicio de sesión. Si la clave de host ya es confiable y
      todavía no hay sesión iniciada, ese corte cuenta como credenciales rechazadas, no como servidor inalcanzable. Las
      claves de esa tanda que no se llegaron a probar se dan por ofrecidas;
    - con más de unas 35 claves (8 intentos de 5) se agotan los intentos antes de la contraseña. No se espera en la
      práctica; no tiene prueba.
- **Fuera del hilo que llama:** leer `known_hosts`, las claves y el agente es síncrono, y quien conecta puede ser el
  hilo de la UI. El conector salta al pool antes de todo eso.
- **Las pruebas nunca tocan el agente del usuario:**
  - con `TEKIUM_SSH_HOME` puesto, el módulo ignora `SSH_AUTH_SOCK` y solo usa `TEKIUM_SSH_AUTH_SOCK`;
  - los agentes de prueba son un ssh-agent real de OpenSSH en un socket corto propio (`ssh-add` corre con su
    `SSH_AUTH_SOCK`) o uno falso en proceso.
- **Windows:** solo si `SSH_AUTH_SOCK` apunta a un socket Unix. La tubería con nombre del agente de OpenSSH para
  Windows no se admite todavía.
- **Pruebas:**
  - protocolo (13): sin socket, ruta imposible, negativa, siete clases de basura, agente mudo dentro del límite,
    tipos filtrados, y el ssh-agent real listando y firmando RSA con SHA-512 (y con SHA-1 sin la bandera);
  - inicio de sesión contra el servidor (11):
    - la única clave del agente (SSH.NET firma la primera petición sin consultar);
    - la segunda de dos (consulta primero);
    - RSA;
    - un archivo cifrado que tiene el agente no pide su frase;
    - un agente que se niega o no responde deja la contraseña;
    - 8 claves rechazadas aún dejan la contraseña;
    - la séptima clave entra sin preguntar;
    - un servidor con `MaxAuthTries=2` pide la contraseña;
    - conectar vuelve enseguida al llamador aunque el agente se cuelgue;
    - sin agente, la contraseña de siempre;
  - el plugin cargado por `PluginHost` usa el agente de la prueba, nunca el "del usuario", y se recolecta igual.
- **Verificado en rojo, una mutación cada uno:**
  - RSA sin la bandera SHA-2;
  - no ofrecer las claves del agente (fallan 4);
  - lanzar al no poder firmar (fallan 2);
  - no dejarle al agente los archivos que tiene;
  - todas las claves en una sola tanda;
  - tratar el corte durante el inicio de sesión como inalcanzable;
  - preguntar antes de probar la tanda siguiente;
  - bloquear el hilo que llama;
  - quitar el límite de espera al agente: la corrida se cuelga.

## 4. Aceptación y medición

### Contrato 0.6: la contraseña rechazada se dice

`SecretQuestion` lleva `Retry` (`init`, `false` por defecto): la pregunta repite una que el servidor rechazó. El diálogo
agrega entonces `dialog.secret.rejected` ("No fue aceptada. Inténtalo de nuevo."). Es un miembro nuevo en un tipo
público, así que el contrato pasa a 0.6 (`ContractVersion.Minor` y `AssemblyVersion` de `Abstractions`). Mientras
Major sea 0, Minor debe coincidir exactamente (ADR 0022), y un plugin 0.5 se rechaza con el motivo de siempre.

`Retry` vale cuando una contraseña en memoria formó parte del intento rechazado. Hay una excepción: un servidor con
MaxAuthTries bajo **corta** el inicio de sesión mientras se ofrecen las claves (`SignInCut`). En ese caso la
contraseña, que va después de las claves, no se probó:
- se conserva y se prueba en la ronda siguiente, que lleva menos claves;
- solo un corte en una ronda sin claves cuenta como rechazo de la contraseña.

Sin esto, una reconexión con el agente lleno de claves ajenas olvidaba la contraseña buena y la volvía a pedir como
rechazada. Lo cubre el test `APasswordTheServerNeverTriedIsKeptWhenItCutsTheSignIn`, que estuvo en rojo antes del
arreglo.

### Aceptación en la ventana

`SftpWindowTests` (App.Tests) usa la ventana headless, el plugin real copiado a su carpeta (`ReferenceOutputAssembly=false`
y un destino que lo copia), el relé, los diálogos reales y el servidor OpenSSH en Docker:
- **Ambos paneles al mismo servidor:**
  - una sola pregunta de clave de host y una sola contraseña;
  - los dos paneles listan;
  - F5 baja un archivo por la misma cola que una copia local. Esto es el criterio de M5 en la tabla de hitos (PLAN §5).
- **Clave declinada:** el panel queda en `PanelUnavailable` con el texto del catálogo y no se envía nada.
- **Contraseña equivocada:** la segunda pregunta dice que la primera no fue aceptada.

Mientras se conecta, el trabajo más largo del dispatcher debe quedar por debajo de 250 ms. Una pausa de 600 ms
inyectada en el hilo de la UI lo pone en rojo. Hallazgo: la ventana no dependía de `ForceYielding`, porque
`PanelViewModel.Fetch` ya lleva la carga al pool. El `ForceYielding` del conector es una segunda capa, y su propio
test lo cubre para otros llamadores.

La duda de "una pregunta abierta y el usuario sale del panel" no se da: el diálogo es modal, sobre la ventana, y no
se puede salir del panel mientras está abierto. Si quien llamó deja de esperar (otra navegación, el cierre), el
intento sigue con el token del módulo y termina con su resultado o con el cierre del módulo (§3a).

### Medición en un enlace lento (`--only SftpWan`)

`dotnet run -c Release --project tests/Tekium.Commander.Benchmarks -- --only SftpWan [--rtt 50] [--size 1024] [--phase list|links|small|big]`.
Es informativa: no tiene presupuesto en PLAN §4 y no forma parte de la corrida completa.

Montaje:
- el servidor de tests con NET_ADMIN y `netem` retrasando todo lo que envía, en Docker sobre loopback;
- el motor sobre una conexión ya abierta, como tras la primera navegación;
- contra el `sftp` de OpenSSH con `-F /dev/null`, la clave del benchmark y sin agente;
- al CLI se le resta su arranque, handshake e inicio de sesión, medido aparte con un `pwd`;
- el archivo grande está recién escrito, en la caché de páginas.

Con `--trace` el servidor registra cada petición SFTP por syslog y la corrida imprime las de una subida y un listado,
en lugar de medir. El registro solo se enciende ahí, para no cargar los demás tests.

Release, macOS, Docker Desktop, +50 ms por ida y vuelta, mediana de 5 listados o 3 copias:

| Operación | Motor | `sftp` CLI (neto) | Motor/CLI |
|---|---:|---:|---:|
| Listar 10 000 entradas | 5,9 s | 6,0 s | 1,0× |
| Listar 1 000 enlaces | 110,9 s → 4,4 s (§7) | 0,9 s | ~120× → 4,8× |
| Subir 100 archivos de 4 KB | 143,7 s → 105,7 s (§6, §8) | 16,8 s | 8,6× → 6,3× |
| Subir 64 MB | 115,8 s → 5,4 s (§5) | 2,3 s | 51× → 2,4× |
| Bajar 64 MB | 2,2 s | 3,8 s | 0,6× |

El archivo grande se midió primero con 64 MB y no con 1 GB: a ~0,55 MB/s, subir 1 GB tardaba media hora por ronda.
Las cifras de 1 GB, tras §5, están en §5.

Las peticiones (con `--trace`) explican las diferencias:
- **Subida (resuelto en §5):** `SftpFileStream.WriteAsync` de SSH.NET espera el estado de cada escritura de 32 KB antes de enviar la
  siguiente: una ida y vuelta por bloque (2 048 × ~56 ms). La lectura sí mantiene varias peticiones en vuelo, y por
  eso bajar es más rápido que con OpenSSH. `UploadFile` de SSH.NET también escribe con varias peticiones en vuelo,
  pero toma un `Stream` de origen y no encaja con `IWriteHandle`, que recibe bloques del motor.
- **Enlaces:** 2 peticiones por enlace, una tras otra (`realpath` + `stat` del destino), para saber si apunta a una
  carpeta. Con 1 000 enlaces son 2 000 idas y vueltas. `ls -l` de `sftp` no resuelve ningún destino.
- **Cada archivo nuevo:** 36 peticiones, todas en serie:
  - SSH.NET antepone un `realpath` a casi toda llamada;
  - el motor sube por los ancestros del destino (`LineageAsync`, un `stat` por nivel);
  - el destino inexistente se confirma **listando su carpeta**, porque un `stat` de SSH.NET no distingue "no
    existe" de "enlace a nada" (§2). Ese costo crece con el tamaño de la carpeta destino;
  - el commit hace dos `rename`.

### Pendiente, cada uno en su propio commit

Donde el arreglo cambia cuántas peticiones se envían (2 a 4), se mide por su número, que es determinista y no
necesita `netem`. La subida (§5) cambia cuántas están en vuelo, no cuántas son: el servidor atiende de a una y su
registro se ve igual, así que esa se mide por tiempo con un margen amplio.
1. ~~Subida con escrituras en vuelo~~: hecho en §5.
2. ~~Nombre inexistente sin listar la carpeta~~: hecho en §6. Lo que sigue queda como registro.
   **Nombre inexistente sin listar la carpeta.** Es lo único que crece con la carpeta.
   - Probar que copiar a una carpeta de 1 000 entradas envía las mismas peticiones que a una vacía.
   - Si ninguna llamada pública de SSH.NET hace `lstat` sin `realpath`, preguntar menos veces desde el motor: una
     lectura por carpeta destino en vez de una por archivo. Es una decisión de arquitectura: ADR y TDD en el motor.
3. ~~Enlaces al listar~~: hecho en §7.
   **Enlaces al listar:**
   - decidir quién necesita saber si el destino es carpeta en el momento de listar;
   - resolverlo bajo demanda o en paralelo acotado;
   - si es en paralelo, repetir los tests de caída y bloqueo.
4. **Costo por operación y por archivo:** en parte en §8; lo que queda es la serie misma (§8, "Lo que queda").
   Lo que sigue queda como registro. el ascenso por ancestros y el doble `rename`. Antes, trazar una copia de 3
   archivos para separar lo que se paga una vez de lo que se paga por archivo.

M5 cumple su criterio funcional: copiar por la misma cola, comprobado en la ventana. En un enlace lento:
- los listados normales y la bajada están a la par de OpenSSH, o mejor;
- los muchos archivos pequeños no lo están (subir y las carpetas con enlaces, sí, desde §5 y §7).

Esas brechas quedaban abiertas y medidas. Cerradas después, en esta misma fecha:
- subir 1 GB: §5;
- muchos archivos pequeños: ADR 0024, que deja 8,1 s contra 16,7 s de OpenSSH a +50 ms.

Quedan tres diferencias, sabidas y aceptadas:
- **1 000 enlaces:** 4,4 s contra 0,9 s. OpenSSH no averigua a dónde lleva cada enlace, y el panel sí lo necesita (§7).
- **Subir 1 GB a +50 ms:** 57,7 s contra 28,8 s, por el tope de 1 MB en vuelo, decidido en §5.
- **Sin latencia:** todo queda a la par de OpenSSH.

## 5. Subida con escrituras en vuelo

`SftpFileStream.WriteAsync` espera la respuesta de cada bloque de 32 KB: una ida y vuelta por bloque. A +50 ms, subir
64 MB tardaba 115,8 s contra 2,3 s de OpenSSH. `UploadFileAsync` de SSH.NET no espera: envía una escritura por cada
lectura de su `Stream` de origen y al final espera todas las respuestas, cierra el archivo y lanza el primer error.

### Cómo encaja con `IWriteHandle`

El motor empuja bloques, y `UploadFileAsync` tira de un `Stream`. Entre ambos:
- **Un `Pipe`** de `System.IO.Pipelines`, que viene en el framework y no es una dependencia nueva. El motor escribe en
  él con contrapresión: como mucho 256 KB por delante de la red.
- **`UploadSource`**, el `Stream` que lee SSH.NET:
  - SSH.NET lo lee por primera vez solo tras abrir el archivo remoto. Esa primera lectura marca el archivo como
    abierto. `CreateFileAsync` espera eso o el fallo de la subida, así que sigue devolviendo `Denied` y `NotFound` al
    crear, sin peticiones de más;
  - limita lo enviado y sin confirmar a **1 MB** (32 escrituras; OpenSSH usa 64). Las confirmaciones llegan por el
    `IProgress` de SSH.NET, que avisa por cada escritura aceptada, en orden.

### Lo que una escritura en vuelo obliga a decidir

- **`Written` ya no quiere decir aceptado por el servidor**, sino tomado. Un rechazo llega en una escritura posterior
  o en el commit, que espera la subida entera antes de poner atributos y renombrar. El progreso va por delante de la
  red como mucho 1 MB más 256 KB.
- **Una escritura rechazada no se confirma nunca.** SSH.NET la lanza solo cuando vuelve a leer, así que esperar
  confirmaciones sin más colgaría la subida con el disco lleno. Si las confirmaciones se detienen 1 s, una barrera
  (`stat` del archivo parcial) pregunta al servidor dónde está. Como responde en orden, esa respuesta llega después de
  todas las escrituras en vuelo:
  - **responde y aún falta confirmación:** alguna falló; la lectura devuelve el bloque y SSH.NET lanza el error antes de
    enviarlo. El disco lleno llega como `Failed`, en menos de 5 s;
  - **no responde en el tiempo de operación:** el servidor se detuvo. La barrera lanza el timeout de SSH.NET, que
    termina como conexión perdida, igual que antes.

  Sin barrera, un servidor congelado ya no termina la copia dentro de su límite: comprobado con una mutación.
- **El tiempo de operación cubre ahora lo que queda en vuelo**, ya no un bloque. Con 1 MB, un enlace de subida de
  menos de ~35 KB/s se toma por detenido al final del archivo. Antes, uno de menos de ~1 KB/s.
  - Es el precio del límite: 2 MB, como OpenSSH, llevaría el umbral a ~70 KB/s.
  - Ningún test lo discrimina: haría falta frenar lo que entra al servidor, y `netem` en el contenedor solo frena lo
    que sale.
- **SSH.NET no cierra el archivo cuando una escritura falla**, y no expone el handle para cerrarlo. Un parcial borrado
  retiene su espacio mientras la conexión siga abierta: lo demostró el test de disco lleno, porque la copia siguiente
  fallaba. Tras una subida rechazada, el manejador borra el parcial y **retira la conexión**
  (`SftpSessions.RetireAsync`): la cierra y espera, y la llamada siguiente conecta de nuevo. Las llamadas en vuelo en
  esa conexión terminan como conexión perdida. Es un caso raro y es la única forma de liberar el espacio.
- **Abandonar una subida** (cancelación, error del motor) cierra el `Pipe` con fin de archivo, no cancela. Así SSH.NET
  termina, cierra el archivo, y el parcial se borra después. Cancelar la subida también dejaría el archivo abierto.
- **Bug previo, corregido de paso:** si cerrar el archivo fallaba (disco lleno), `DisposeAsync` nunca borraba el
  parcial, porque cierre y borrado compartían el `try`.

### Tests

`SftpSessionTests` contra el servidor OpenSSH:
- **4 MB a +100 ms:** 128 bloques. Uno a uno serían al menos 12,8 s; el test exige menos de 4 s. Antes tardaba 14,8 s
  y ahora 2,2 s.
- **Contenido íntegro:** 3 MB y algo, en trozos desiguales, comparados por SHA-256 en el servidor.
- **Disco lleno:** un tmpfs de 1 MB en el contenedor. Resultado `Failed` y no conexión perdida, en menos de 5 s, sin
  parcial, y la copia siguiente cabe.
- Siguen en verde las caídas en cada fase, el servidor congelado (14,2 s dentro del límite de 18), la cancelación, la
  escritura nunca confirmada y el listado mientras se escribe en la misma conexión.

### Medición

Release, macOS, Docker Desktop, mediana de 3, archivo recién escrito:

| Subida | Antes | Ahora | `sftp` CLI (neto) |
|---|---:|---:|---:|
| 64 MB a +50 ms | 115,8 s | 5,4 s | 2,3 s |
| 1 GB a +50 ms | (~30 min, no medido) | 56,3 s | 28,9 s |
| 1 GB a +0 ms | — | 4,7 s | 4,8 s |

Bajar 1 GB, que no cambia: 21,8 s a +50 ms (OpenSSH 31,0 s) y 5,4 s a +0 ms (OpenSSH 6,1 s).

Sin latencia, la subida queda a la par de OpenSSH: el puente no cuesta ancho de banda local. A +50 ms, la mitad de
velocidad es exactamente el límite de vuelo: 1 MB por ida y vuelta da 20 MB/s, unos 51 s por GB; los 2 MB de
OpenSSH dan la mitad. Subir el límite a 2 MB igualaría a OpenSSH a cambio de llevar a ~70 KB/s el umbral del enlace
lento descrito arriba. **Decidido: queda en 1 MB** (2026-12-02). Se prefiere que un enlace lento no se tome por
detenido antes que igualar a OpenSSH en archivos grandes sobre enlaces con mucha latencia.

Las peticiones por archivo no cambian (`--trace`: las mismas 36 por un archivo pequeño), así que los archivos pequeños
siguen igual: su costo es el número de idas y vueltas, no el ancho de banda (§4, pendientes 2 y 4).

## 6. Comprobar el destino sin listar su carpeta

Antes de copiar un archivo, el motor pregunta qué hay en el destino, para preguntar al usuario antes de mover datos.
En SFTP, un `stat` de un nombre inexistente lista la carpeta entera (§2): SSH.NET antepone `realpath` a toda llamada y
no ofrece ninguna pública que haga `lstat` o `readlink` sin él. Así, "no existe" y "enlace a nada" solo se distinguen
listando. Copiar a una carpeta de 1 000 entradas costaba un listado de 1 000 entradas por archivo.

### Decisión: resolver primero, `stat` solo si hay algo

La comprobación previa es solo consultiva: decide el `rename` final, que nunca reemplaza. Así que ahora:
- `TargetBeforeCopyAsync` pregunta primero `ResolveAsync`, que en SFTP cuesta un `realpath` y un `lstat`;
- `NotFound` significa que no hay nada a lo que llegar: se copia sin más;
- cualquier otra respuesta pide la entrada completa como antes, incluido un `Resolved` de un proveedor que no
  comprueba.

Un **enlace a nada** tampoco lleva a ninguna parte, así que ya no se ve antes de copiar. Lo encuentra el `rename`, que
responde `AlreadyExists`. Después, el `stat` posterior, que sí es completo, lo ve como enlace, y el motor lo salta
como otro tipo (`KindMismatch`), igual que antes. **Cambio de comportamiento, para todo proveedor:** eso ocurre
después de copiar los datos. El temporal se borra.

Siguen con el `stat` completo, porque deciden y no son consultas:
- lo que se consulta después de un `AlreadyExists` en `PlaceFileAsync` y `MoveByRenameAsync`. Con una consulta barata,
  un enlace a nada haría reintentar el `rename` hasta `MaxAlternatives` y fallar;
- `FreeNameAsync`, que solo corre en conflictos. Ahí un candidato que fuera enlace a nada se elegiría una y otra vez.

### Contrato

No cambia la API, así que sigue en 0.6. Se precisa la documentación de `ResolveAsync`: un nombre que no lleva a
ninguna parte es `NotFound`, y debe ser barato de saber. Los cuatro proveedores con escritura (local en Unix y Windows,
SFTP y memoria) ya cumplían; zip y tar son de solo lectura y nunca son destino. Un plugin que responda otra cosa solo
pierde el ahorro.

Dos tests nuevos del contrato de proveedor, en verde en memoria, local y SFTP:
- **`RenameWithoutReplaceRefusesALinkToNothing`:** es el paso en que ahora se apoya todo. Contra OpenSSH responde
  `AlreadyExists`, no `Failed`.
- **`ResolvingANameThatLeadsNowhereIsNotFound`.**

### Tests

- **Motor, test primero, con el sistema de archivos en memoria:**
  - sin nada en el destino, ningún `stat` del destino antes de crear;
  - un enlace a nada en el destino se sigue saltando como otro tipo, sin temporal y sin tocar el enlace.
- **Servidor, contando peticiones:** copiar un archivo a una carpeta de 1 000 entradas envía exactamente las mismas
  peticiones que a una vacía, y ningún `opendir`. Son 31 peticiones por archivo, frente a 36: el `stat` de 7 pasa a un
  `resolve` de 2. Lo cuenta el registro del servidor (`SshTestServer.TryStartTraced`, sin `NET_ADMIN`).
- Con el `stat` de antes, fallan los dos: el del motor y el del servidor (mutación).

### Medición

Release, macOS, Docker Desktop, +50 ms, mediana de 3: subir 100 archivos de 4 KB a una carpeta nueva pasa de 143,7 s
a 116,8 s. Son 5 idas y vueltas menos por archivo (5 × ~56 ms × 100 ≈ 28 s). OpenSSH tarda 16,8 s: sigue a 7×.

Lo que queda por archivo, unas 21 peticiones en serie, es el pendiente 4 de §4:
- el `realpath` que SSH.NET antepone a cada llamada;
- el `.part` del plugin encima del temporal del motor, con su doble `rename`;
- `Exists`, `GetAttributes` y `SetAttributes`;
- el `stat` final para el registro de deshacer.

En este caso la carpeta destino era nueva y pequeña. La ganancia crece con el tamaño de la carpeta, porque antes cada
archivo la listaba.

## 7. Enlaces al listar, resueltos juntos

Al listar, el panel necesita saber si cada enlace lleva a una carpeta:
- para ordenar, con las carpetas primero;
- para dibujar la fila;
- para decidir qué hace Enter.

No se puede dejar para después: un enlace a carpeta quedaría ordenado entre los archivos. Cada enlace cuesta dos
peticiones en serie (el `realpath` de SSH.NET y un `stat`), y se hacían de a una: 1 000 enlaces eran 2 000 idas y
vueltas, 110,9 s a +50 ms.

### Decisión

El listado recorre las entradas y aparta los enlaces. Después los resuelve con `Parallel.ForAsync`, hasta 32 a la vez
(`LinkProbes`), sobre la misma conexión. SSH.NET admite peticiones simultáneas en un `SftpClient`: ya lo usaba el
listado mientras se escribe.
- El número de peticiones no cambia; cambia cuántas van juntas.
- Los enlaces se agregan al final del listado. El orden de un listado no está definido: lo ordena la vista.
- El primer fallo que no es de un enlace concreto termina todas las consultas y el listado con él. Un enlace a nada
  o a donde no se puede mirar sigue mostrándose como enlace a archivo.
- 32 es una carga modesta para el servidor, y 1 000 enlaces quedan en unas 30 rondas.

### Tests

- **200 enlaces de tres tipos a +100 ms** (a carpeta, a archivo, a nada): cada uno con su tipo, en 2,2 s. De a uno
  serían al menos 40 s; el test exige menos de 8 s. Antes del cambio agotaba los 30 s del test.
- **La teoría de caídas gana una fase `links`** (3 000 enlaces, caída a los 0, 30 y 150 ms): siempre
  `Unavailable:ConnectionLost`, nunca una excepción.
- **Servidor congelado mientras se resuelven los enlaces**, con tiempo de operación de 3 s: el listado termina como
  conexión perdida 6,1 s después de la pausa.
  - Lo mismo resolviendo de a uno (6,1 s), así que no lo causa el paralelismo. Las consultas que esperan juntas
    vencen juntas, y no una vez por consulta.
  - El doble del tiempo de operación probablemente lo pone SSH.NET (dos esperas de 3 s, quizá un reintento de su
    `realpath`). No lo verifiqué.

### Medición

Release, macOS, Docker Desktop, +50 ms, mediana de 5: listar 1 000 enlaces pasa de 110,9 s a 4,4 s. `sftp` tarda
0,9 s, pero no resuelve ningún destino. Las peticiones son las mismas (`--trace`: 11 para 3 enlaces).

## 8. Archivos pequeños: commit por la entrada, costo por archivo fijado

### Qué cuesta cada archivo

Un test contra el servidor (`EachFileCostsAKnownNumberOfRequests`) copia una carpeta de 1 archivo y otra de 3. Lo
que cuesta cada archivo de más es la mitad de la diferencia: 21 peticiones, todas en serie. El número queda fijado en
el test: una llamada que agregue idas y vueltas por archivo lo rompe, y quien quite una lo baja.

Ahora son 19:

| Paso | Peticiones | ¿Se puede quitar? |
|---|---:|---|
| `resolve` del destino (§6) | 2 | no |
| `Exists` al crear | 2 | no, el contrato devuelve `AlreadyExists` al crear |
| subida: `realpath`, abrir, escribir, cerrar | 4 | no |
| commit del plugin | 5 (antes 7) | — |
| `rename` del motor (sondea el origen, por enlaces) | 4 | no, D36 |
| `stat` final para el registro de deshacer | 2 | no, guarda lo que el servidor tiene (segundos enteros) |

### Se descartó: quitar el `.part` del plugin

El motor ya escribe en un temporal propio, con el mismo formato de nombre. El contrato de `IWriteHandle` dice que un
archivo sin commit queda y lo borra quien llama, y el proveedor local escribe directamente en el nombre pedido. Abrir
directamente ahorraría 5 peticiones por archivo.

Un test de contrato nuevo lo impidió: **`CreateAtALinkToNothingNeverCreatesItsTarget`**. Crear sobre un nombre
ocupado por un enlace a nada nunca debe crear lo que el enlace apunta. SSH.NET resuelve con `realpath` toda ruta que
abre, y el `realpath` de OpenSSH convierte un enlace a nada en su destino inexistente. Abrir directamente crearía ese
destino, quizá fuera de la carpeta. El `.part`, con un nombre que nunca es un enlace, es parte de la regla "nunca por
ruta" (D36), no solo de la atomicidad. Se queda.

### Bug previo, corregido

El test estaba en rojo **con el código de entonces**. El commit renombraba con `RenameFileAsync(part, path)`, que
también resuelve `path`, así que un parcial terminaba en el destino del enlace. El motor no lo pisaba (su temporal
nunca es un enlace); un llamador directo del contrato sí.

Ahora el commit trabaja sobre la entrada del parcial (`ISftpFile`), como el `rename` del proveedor (§2):
- una consulta (`GetAsync`, `realpath` + `lstat`);
- `UpdateStatus`, que envía el `setstat` con la ruta propia de la entrada, sin `realpath`;
- `MoveTo`, que envía el destino tal cual y después un `realpath`.

Un `rename` simple rechaza cualquier nombre existente, enlace incluido. Son 5 peticiones en vez de 7. El test pasa en
memoria, local y SFTP.

### Medición

Release, macOS, Docker Desktop, +50 ms, mediana de 3: 100 archivos de 4 KB pasan de 116,8 s a 105,7 s. OpenSSH tarda
16,8 s, a 6,3×. Cuadra con 19 idas y vueltas de ~56 ms por archivo.

### Lo que queda

Las 19 peticiones por archivo son casi todas necesarias. La brecha restante es la serie: el motor copia un archivo
tras otro. OpenSSH también va en serie, pero con unas 3 peticiones por archivo.

Solo copiar varios archivos a la vez la cerraría. Eso cambia el orden de las preguntas, el registro y el orden del
deshacer, el progreso, y la parada ante `Unavailable`. Necesita su propio ADR y es una decisión de producto: no se
hizo aquí. Resuelto en [ADR 0024](0024-copias-en-paralelo.md): 8,1 s a +50 ms, contra 16,7 s de OpenSSH.
