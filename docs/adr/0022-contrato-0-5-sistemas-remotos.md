# 0022 — Contrato 0.5: sistemas de archivos remotos

**Estado:** aceptada · 2026-12-02 · M5, segundo paso

## Contexto

ADR 0021 eligió SSH.NET y fijó cómo se confía en un servidor y qué se guarda de las credenciales. Antes de escribir el
plugin SFTP, el contrato y el host necesitaban cuatro cosas:

- una ruta que diga **en qué servidor** está;
- un resultado para "el servidor no está al alcance";
- una forma de que el plugin **pregunte** al usuario;
- un **cierre** del módulo antes de descargarlo, porque un cliente conectado retiene el contexto del plugin (spike de
  ADR 0021).

Además, un solo proveedor `sftp` servirá a muchos servidores, así que "mismo proveedor" deja de significar "mismo
sistema de archivos".

## Decisión

### Rutas

- **`VfsPath.Authority`** (`VfsAuthority`: usuario, host, puerto), nula para rutas locales y archivos comprimidos.
  Moverse dentro del sistema de archivos la conserva.
- **Una sola normalización:** `VfsAuthority.TryCreate` (el constructor es privado).
  - El host pasa a minúsculas; el usuario se guarda como se escribió, porque puede distinguir mayúsculas.
  - Se rechazan las partes vacías, los caracteres de control y los puertos fuera de 1–65535.
  - Se rechaza `:` en el usuario: **una ruta nunca lleva contraseña**. Se admite `@` (cuentas `usuario@dominio` de
    algunos proveedores de hosting): el host va después de la última.
- **La ruta guarda la autoridad completa, resuelta al escribirla.** Si falta el usuario, se usa el de la sesión del
  SO. Si falta el puerto, se usa el que el módulo registró para el esquema (`IModuleRegistry.AddRemoteScheme`, solo
  datos, como los formatos de ADR 0016). Así dos formas de escribir el mismo servidor son iguales, y la protección de
  "copiar dentro de sí mismo" funciona. Cuando llegue `~/.ssh/config`, sus alias se resolverán en este mismo punto,
  con un gancho del contrato.
- **Cómo se muestra** (`VfsPaths.Display`):
  - una ruta local, tal cual;
  - cualquier otro sistema de archivos, `esquema://usuario@host:puerto/ruta` (o `mem:///a` sin autoridad);
  - dentro de un archivo comprimido, la ruta del archivo seguida de la interior, también si el archivo está en un
    servidor.
- **Cómo se escribe** (`VfsPaths.FromTyped`, que ahora devuelve la union `TypedLocation`):
  - `esquema://…` lleva a ese sistema de archivos;
  - `file://` seguido de una ruta del SO, al disco local;
  - una ruta sin esquema, al sistema de archivos actual, como antes (dentro del archivo comprimido si coincide).
  - Se rechazan (`AddressRejected`), sin ir a ningún lado: una contraseña en la dirección, un servidor para un esquema
    que nadie registró como remoto, y una dirección mal formada. La contraseña se detecta antes que cualquier otro
    problema, para que ningún mensaje la repita. La barra conserva el texto y el panel dice por qué;
    el diálogo de F5/F6 lo muestra como problema.
- La barra y el destino de F5 interpretan el texto contra su propia carpeta. Por eso lo que se muestra vuelve a la
  misma ubicación desde cualquier lado (local, archivo comprimido, servidor, archivo comprimido en un servidor), con
  `file://` para lo local visto desde otro sistema. Lo prueba una matriz en Core.
- **`VfsPaths.SameFileSystem`**: mismo esquema, autoridad y contenedor. El motor renombra, copia del lado del
  proveedor o compara identidades solo si es el mismo proveedor **y** el mismo sistema de archivos; deshacer, igual.
  `IsSameOrUnder` también compara la autoridad.

### Resultado nuevo

- **`Unavailable(Path, Reason)`**, con estos motivos: `Unreachable`, `AuthenticationFailed`, `HostKeyDeclined`,
  `HostKeyChanged` y `ConnectionLost`. Es un caso nuevo en las unions de listar, stat, abrir, leer, copiar, crear
  carpeta, renombrar, borrar, crear archivo, escribir, confirmar y resolver, y en el `ItemError` del motor. Las de
  papelera y restaurar no lo llevan: son locales.
- **Clave cambiada y clave no aceptada son motivos distintos.** La primera puede ser un ataque y se dice así.
- **Resolver un enlace (`ResolveResult`) también lo lleva:** lo implementa todo proveedor escribible, remoto incluido.
- **El motor se detiene en la primera entrada `Unavailable`** (`OperationEnd.Interrupted`). Su token se cancela, así
  que no falla cada entrada restante contra un servidor que ya no está, cada una con su propio tiempo de espera. El
  informe lo dice arriba.
- **El adaptador local nunca lo produce.** Donde el tipo lo admite, lo trata como `Failed`.
- **En el plugin de archivos comprimidos, en cambio, es real:** un zip en un servidor que se cae.

### Preguntas al usuario

- **`IModuleRegistry.Prompts`** (`IUserPrompts`): confiar en una clave de servidor, y pedir una contraseña, una frase
  de paso o la respuesta a un mensaje del servidor.
  - **Tipado:** el host redacta las preguntas con su catálogo (invariante 8). La huella, el algoritmo y la ruta de la
    clave son datos. El texto que manda el servidor no es de confianza: el host le quita los caracteres de control y
    lo muestra como "del servidor".
  - **Cancelable.** "Rechazado" (`Declined`: el usuario dijo que no, o no había a quién preguntar) es distinto de
    "cancelado" (quien preguntó se rindió).
- **`PromptRelay`, en Core,** existe antes que la ventana. Sin una ventana conectada responde `Declined`. Con ella,
  reenvía las preguntas **de una en una**, entre todos los módulos. Una pregunta cancelada mientras esperaba no se
  muestra, y la siguiente sigue esperando a la que está en pantalla.
- **Las ventanas de diálogo reales llegan con el plugin SFTP.** Hasta entonces la app no conecta ninguna, y toda
  pregunta se rechaza.
- **Una sola conexión en curso por servidor** es responsabilidad del plugin: dos paneles y una operación no deben
  producir tres diálogos.

### Cierre y almacenamiento

- **Cierre del módulo:** un módulo con recursos implementa `IAsyncDisposable`.
  - `PluginHost.UnloadAsync` primero lo quita del catálogo, para que no le lleguen llamadas nuevas. Después espera su
    `DisposeAsync`, con 5 s como límite, y por último descarga el contexto.
  - Si el cierre lanza o no termina, se informa (`PluginUnloading.ShutdownProblem`) y la descarga sigue. En ese caso
    el plugin suele quedar en memoria.
  - Regla para el plugin: después del cierre, toda llamada que ya tenía el proveedor responde con un resultado
    (`Unavailable` o `Cancelled`), nunca con `ObjectDisposedException`.
- **`IModuleRegistry.StorageDirectory`:** una carpeta propia de cada módulo bajo los datos de la app. Es
  `~/Library/Application Support/TekiumCommander/modules/<id>` en macOS, `%APPDATA%` en Windows y `$XDG_DATA_HOME`
  (o `~/.local/share`) en Linux. El módulo la crea cuando la necesita. Es nula en las pruebas, y el módulo guarda
  entonces en memoria. Ahí irá el archivo de claves aceptadas de ADR 0021.
- **El destino de F5/F6 en un servidor caído** dice el motivo (el mismo mensaje que el panel), no "no es una carpeta".
- **Al descargar,** un panel que quedó en un servidor sin proveedor va a la carpeta personal. Uno dentro de un archivo
  comprimido va, como antes, a la carpeta que lo contiene, si esa carpeta sigue servida.
- **Contrato 0.5:** hay casos nuevos en unions públicas y miembros nuevos en `IModuleRegistry`, así que un plugin 0.4
  no carga. Ampliado después a 0.6 por `SecretQuestion.Retry` (ADR 0023 §4), y a 0.7 por el ancho de transferencia (ADR 0024).

## Consecuencias

- **Pruebas:**
  - Core: normalización, direcciones escritas (con `@` en el usuario y la contraseña detectada primero) y la matriz
    de ida y vuelta.
  - `PromptRelay`: preguntas de una en una, también con una cancelada en espera. Sus esperas tienen límite, así que un
    relé roto falla en vez de colgarse.
  - Catálogo: esquemas remotos, preguntas y carpeta propia.
  - Motor, con el proveedor en memoria haciendo de servidor:
    - mover entre dos servidores de un proveedor nunca renombra, y deshacerlo tampoco;
    - dentro de un servidor, mover y deshacer sí renombran;
    - una conexión perdida detiene la copia en la primera entrada y no deja temporales.
  - Host de plugins: la sonda ahora tiene un hilo propio y se recolecta solo si se cierra. Un cierre que se cuelga o
    que lanza se informa y la descarga sigue.
  - App:
    - cada motivo de `Unavailable` tiene su mensaje en el panel y en el informe;
    - una dirección rechazada no navega y dice por qué;
    - un destino de F5 caído o con contraseña se vuelve a pedir con el motivo;
    - un panel en un servidor descargado va a la carpeta personal.
- **Verificado en rojo, una mutación cada uno y con el build limpio:** fallan las pruebas que corresponden si se quita
  o se rompe:
  - la serialización del relé;
  - `SameFileSystem` en el motor y en deshacer;
  - la parada ante `Unavailable`;
  - el cierre del módulo;
  - el rechazo de la contraseña;
  - la autoridad en `IsSameOrUnder`;
  - las minúsculas del host;
  - el puerto por omisión;
  - el rechazo en la barra;
  - la vuelta a la carpeta personal;
  - quitar los esquemas remotos al descargar.
- **Las pruebas de la app que esperaban `/dst`** para un sistema en memoria ahora esperan `mem:///dst`: es el cambio
  de presentación, no un arreglo.
- **El mensaje de una dirección rechazada se traduce al mostrarlo**, así que cambia con el idioma en caliente.
- **El proveedor en memoria de pruebas** devuelve las rutas con la autoridad que recibió. Es la regla para todo
  proveedor: responder en el mismo sistema de archivos que se le pidió.
- **`VfsPath` creció otro campo de referencia.** List100k medido alternando con el commit anterior en el mismo estado
  (directorio existente sin tocar, cercano a la primera visita de ADR 0011): 244,3–244,6 ms ahora frente a
  245,4–247,4 ms antes, sin asignaciones por operación. Sin diferencia.
- **Pendiente para el plugin SFTP:**
  - las ventanas de diálogo de clave y contraseña;
  - una sola conexión en curso por servidor;
  - el archivo de claves aceptadas.
- **Límite:** desde fuera de un archivo comprimido, una ruta escrita dentro de él no se reconoce como tal (ADR 0016).
  Como los archivos comprimidos son de solo lectura, nunca son destino.
