# 0020 — Descarga de un plugin tras uso real

**Estado:** aceptada · 2026-12-02 · M4, aceptación

## Contexto

La aceptación de M4 es entrar a un `.zip` como si fuera carpeta y descargar el plugin sin fugas. ADR 0015 probó la
descarga con el plugin usado solo por el catálogo. En la app real el plugin pasa por más manos: paneles que entran y
salen, el historial, una copia que lee del archivo, el índice en caché. Cualquiera de ellas puede retener un tipo del
plugin, y el contexto colectible no se descarga mientras algo lo referencie. Además, un panel que sigue dentro del
archivo cuando el plugin se va mostraría una ubicación que ya nadie sirve.

## Decisión

- **`AppPlugins`** (antes `PluginStartup`, ADR 0018) carga y también descarga. `UnloadAsync(id, ventana)`:
  1. espera a que terminen las operaciones en curso, que pueden tener abiertos manejadores del plugin;
  2. quita sus registros del catálogo y descarga su contexto (`PluginHost.Unload`);
  3. saca de sus rutas a cada panel que siga dentro: lo lleva a la carpeta que contiene el archivo más externo, con el
     cursor sobre él, como un Backspace desde la raíz del archivo.
- Devuelve la referencia débil al contexto. Seguir viva después de recolectar es una fuga.
- **Lo que la app guarda del plugin son solo datos del contrato:** rutas (`VfsPath`, `VfsContainer`), listados
  (`DirectoryListing`) e informes. El proveedor se resuelve en cada llamada y no se guarda (ADR 0016). Así el
  historial puede conservar rutas dentro del archivo: volver a una de ellas después de descargar muestra "sin proveedor".
- Todavía no hay interfaz para descargar un plugin. La capacidad existe en `AppPlugins` y queda para cuando haya un
  administrador de plugins.

## Consecuencias

- **Prueba de aceptación sobre la ventana real**, con el plugin cargado por la ventana desde su carpeta:
  1. Enter en `a.zip`, Enter en `docs`, y dos Backspace hasta afuera;
  2. de nuevo adentro, F5 copia `docs` al disco;
  3. con el panel todavía dentro del zip, la descarga lo saca a la carpeta del archivo con el cursor sobre `a.zip`;
  4. el contexto se recolecta.
- **Verificada en rojo** de dos formas:
  - un panel que retiene el último proveedor que usó produce la fuga y la prueba la detecta;
  - sin sacar los paneles, falla la ubicación.
- **Segunda prueba:** una descarga pedida mientras una copia desde el zip espera una respuesta del usuario no termina
  ni quita el formato hasta que la copia acaba. Verificada en rojo quitando la espera. Su `finally` libera la copia,
  porque si no, una falla dejaba la ventana esperándola al cerrarse.
- 15 corridas seguidas de las dos pruebas y 4 de la suite completa con recompilación, sin fallos.
- **Queda sin explicar** una falla de la prueba de fugas de `Plugins.Tests` (plugin real usado por el catálogo), vista
  una sola vez antes de este paso y sin mensaje. No se reprodujo en unas 70 corridas, varias bajo carga.
