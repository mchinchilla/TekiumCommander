# 0055 — Ver y cerrar las sesiones remotas; teclas de borrado de cada sistema

**Estado:** aceptada · 2026-12-08 · M6

## Contexto

El usuario lo reportó así: una conexión SFTP abierta no se podía cerrar, ni borrándola de las guardadas. Además, al
escribir una ruta local en la barra de un panel que estaba en el servidor, se pedía la contraseña de esa conexión.

La causa son dos decisiones anteriores que, juntas, dejaban al usuario sin salida:

- **ADR 0023:** la sesión vive en el plugin hasta cerrar la app, y la contraseña queda en memoria. La app no sabía qué
  sesiones había ni podía terminarlas.
- **ADR 0022:** una ruta escrita sin esquema se interpreta en el sistema de archivos del panel. Así,
  `/Users/ana/Downloads` en un panel SFTP es `sftp://…/Users/ana/Downloads`.

Borrar una conexión guardada solo borra el dato: no cierra nada ni mueve el panel.

En el mismo pedido llegaron otras dos cosas:

- borrar con las teclas de cada sistema: ⌘⌫ como en Finder, y Supr en Windows y Linux;
- cerrar una pestaña sin conocer el atajo, con un botón en la pestaña misma.

## Decisión

### 1. Contrato 0.17: `IRemoteSessions`

- **`IModuleRegistry.AddRemoteSessions(IRemoteSessions)`**, una por esquema. Una segunda para el mismo esquema se
  rechaza con `SchemeTaken`.
- **`Open`** devuelve los servidores conectados o conectando: `RemoteSession(Authority, IsConnected)`. Se lee en el
  momento y desde cualquier hilo. La app copia lo que recibe y no guarda nada del módulo.
- **`Changed`** avisa desde cualquier hilo que `Open` pudo cambiar. Quien escucha vuelve a leer, así que un aviso de
  más no cuesta nada.
  - El catálogo se suscribe al registrar y se da de baja al descargar el módulo. Después reenvía un solo
    `SessionsChanged`.
  - Ningún delegado de la app queda en el objeto del módulo. La prueba de descarga del plugin real lo verifica: conecta,
    desconecta, vuelve a conectar, descarga y el contexto se recolecta.
- **`DisconnectAsync(authority)`:**
  - termina un intento en curso;
  - cierra la conexión: las llamadas que aún la usan terminan como conexión perdida;
  - olvida la contraseña de ese servidor, así que volver a entrar la pide de nuevo;
  - las frases de paso de las claves no se olvidan, porque son de un archivo y no de un servidor;
  - si no hay nada que cerrar no es un error, y después del cierre del módulo no hace nada.
- **Contrato 0.17:** solo agrega cosas.

### 2. El plugin SFTP

- **Cada intento de conexión tiene su propia cancelación,** enlazada a la del módulo. Desconectar mientras se conecta
  (por ejemplo, con la contraseña aún por darse) cancela solo ese intento.
  - Si el intento conecta de todos modos, la conexión se cierra y no se entrega a nadie.
- **Los avisos salen del hilo de quien llama y fuera del candado.** Se avisa en cada caso:
  - al empezar y al terminar un intento;
  - al retirar o perder una conexión;
  - al desconectar y al cerrar el módulo;
  - con el `ErrorOccurred` de SSH.NET, cuando el keep-alive encuentra muerta una conexión inactiva.
- **Leer `Open` antes de la primera conexión no carga SSH.NET.** Lo que toca tipos de la biblioteca vive en métodos
  aparte (ADR 0023 §1). La prueba del plugin lo verifica.

### 3. La app: «en uso» y no solo «conectado»

- **Un servidor está en uso si se cumple cualquiera de estas condiciones:**
  - el módulo tiene una sesión con él o está conectando;
  - algún panel o pestaña está en él, también dentro de un archivo comprimido que vive ahí.
  - Así se cubre el caso del reporte: un panel en el servidor, sin sesión, que pedía la contraseña.
- **Botón sobre los paneles, al inicio de las opciones de vista.** Solo se ve mientras hay algún servidor en uso.
  - Muestra el ícono de Conexiones y cuántos servidores hay: un número solo, sin frase que pluralizar.
  - Al pulsarlo se abre una lista. Cada fila tiene el nombre guardado (o la dirección), la dirección, el estado
    (conectado, conectando o «sin conexión, hay un panel ahí») y un botón Desconectar.
  - No va en la barra de herramientas, que está oculta por omisión (ADR 0033).
  - La lista se abre centrada bajo el botón, sin un lado fijo, para que RTL no la desplace (invariante 10).
  - **El arranque no cambia:** mediana de 725,0 ms antes y 727,3 ms después, hasta el primer cuadro. Se hicieron 16
    corridas intercaladas de cada versión, con publicación Release, `TEKIUM_EXIT_AFTER_FIRST_RENDER` y una carpeta de
    30 archivos recién creada. El botón oculto no se mide ni se dibuja.
- **Desconectar sigue este orden:**
  1. primero, todo panel o pestaña en ese servidor va a la carpeta personal, como al descargar un plugin (ADR 0022);
     una pestaña restaurada que no se mostró solo cambia adónde abrirá, sin leer nada;
  2. después, el módulo cierra la sesión.
  - En el orden inverso, un panel que aún está ahí volvería a conectar en su siguiente listado y pediría la
    contraseña otra vez.
- **No se desconecta mientras corre una operación,** porque puede estar escribiendo en ese servidor. Los botones se
  desactivan y la lista dice por qué. Es la misma prudencia que la descarga de plugins (ADR 0020).
- **La ventana Conexiones** marca con su estado cada servidor guardado u ofrecido que está en uso.
  - Agrega el botón Desconectar para el que está seleccionado.
  - Al abrirse vuelve a leer qué hay en uso, porque una conexión que murió en silencio puede no haber avisado.
- **Borrar una conexión guardada no desconecta.** Borrar quita un dato; desconectar es una acción explícita. El mismo
  servidor puede estar abierto desde una dirección escrita o desde otra entrada.

### 4. Teclas de borrado de cada sistema

- F8 y Mayús+F8 siguen en todos los sistemas, como en Total Commander.
- **Windows y Linux:** Supr envía a la papelera y Mayús+Supr borra definitivamente, como en el Explorador y los
  gestores de Linux.
- **macOS:** ⌘⌫ envía a la papelera y ⌘⌥⌫ borra definitivamente, como «Eliminar inmediatamente» de Finder. Supr (fn+⌫)
  no borra, igual que en Finder.
- **Las tres preguntan igual que F8,** porque el resto de las operaciones también pregunta (ADR 0013). Ninguna actúa
  dentro de un cuadro de texto.
- La correspondencia vive en `DeleteKeys`, con el sistema como parámetro. Así se prueba entera en cualquier sistema de
  CI.
- La ayuda del botón Borrar de la barra lo dice: «F8, ⌘⌫» en macOS y «F8, Delete» en los demás.

### 5. Una contraseña nunca es vacía

- En el diálogo de inicio de sesión, OK y Enter esperan a que se escriba algo, tanto para una contraseña como para la
  frase de paso de una clave. SSH no tiene contraseñas vacías, y una clave que pregunta tiene frase.
- Antes, aceptar el campo vacío gastaba un intento contra el servidor y volvía con «no fue aceptada».
- La respuesta a una pregunta propia del servidor (keyboard-interactive) sí puede ir vacía.

### 6. Cerrar una pestaña con el ratón

- **Cada pestaña lleva una × pequeña,** tenue hasta que el puntero pasa encima. Su ayuda dice «Cerrar pestaña» y el
  atajo (Ctrl+W o ⌘W).
- Los otros caminos siguen igual: Ctrl/⌘+W y el clic con el botón central (ADR 0041).
- La tira de pestañas solo aparece con más de una, así que la última de un lado nunca muestra una × que no podría
  cerrarla.

## Lo que no hace

- **No cambia la regla del ADR 0022.** Una ruta sin esquema escrita en un panel remoto sigue siendo de ese servidor.
  Para ir al disco local desde ahí se escribe `file:///ruta`, o se desconecta primero.
- **No hay desconexión automática por inactividad.**

## Consecuencias

- **Contrato 0.17:** el miembro `IModuleRegistry.AddRemoteSessions` y los tipos `IRemoteSessions` y `RemoteSession`.
- **Catálogo:** 7 claves nuevas (`open_connections.*` y `tabs.close`), en `en` y `es`.
- **Pruebas:**
  - Core: el registro, el reenvío de avisos y la baja al descargar (5); el servidor de una ruta, también dentro de un
    archivo comprimido (3).
  - Plugin: desconectar mientras se conecta, desconectar una conexión real con su aviso, olvidar la contraseña y nada
    después del cierre (4).
  - Plugin real: `Open` sin cargar SSH.NET, y conectar, desconectar, volver a conectar y descargar. La contraseña se pide
    dos veces, así que desconectar la olvidó de verdad.
  - App:
    - el botón y su lista, y el orden de desconectar, con captura;
    - una pestaña que no está en pantalla;
    - la ventana Conexiones, con captura;
    - la lista del botón, abierta con un clic real y su Desconectar pulsado, con captura;
    - la × de la pestaña, con un clic real que cierra una pestaña sin mostrarla, con captura;
    - el diálogo no acepta una contraseña vacía;
    - las teclas de borrado del sistema en la ventana real;
    - la tabla de `DeleteKeys` (10 casos).
