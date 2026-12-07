# 0054 — Los paneles siguen los cambios hechos fuera de la app

**Estado:** aceptada · 2026-12-06 · M6

## Contexto

El usuario borró dos archivos desde una terminal, y el panel los siguió mostrando. Un panel solo volvía a leer su
carpeta al navegar, después de una operación de la app, con Ctrl/⌘+R o al mostrar su pestaña. El ADR 0041 lo dejaba
dicho: «No hay vigilancia de cambios».

## Decisión

### 1. El contrato (0.16): «algo cambió», nunca qué

- **`IWatchableFileSystemProvider`**, opcional como la papelera (ADR 0013): `Watch(VfsPath, Action changed)` devuelve
  `WatchResult(DirectoryWatched, NotFound, Denied, Failed)`. Con `DirectoryWatched` quien llama es dueño de la vigilancia
  y la libera para terminarla.
- **El aviso no dice qué cambió, y el panel relee la carpeta entera.** Aplicar los eventos uno a uno obliga a
  reconciliar eventos perdidos, fusionados o desordenados. Por ejemplo, FSEvents fusiona las banderas: un `rm` llegó como
  «creado + cambiado + borrado» (medido). Releer evita esa clase de errores. Tampoco es una caché: el listado sale del
  sistema cada vez.
- También se avisa cuando la vigilancia ya no puede decir nada: un desbordamiento o la carpeta misma borrada. El panel
  relee y lo averigua.
- Un proveedor que no lo implementa sigue como antes: los archivos comprimidos, SFTP y los plugins de terceros.

### 2. El disco local: `FileSystemWatcher`

- Por debajo usa FSEvents en macOS, inotify en Linux y ReadDirectoryChangesW en Windows. No hace falta P/Invoke propio
  ni reflection.
- Vigila nombres, carpetas, tamaño, hora de escritura y atributos (lo oculto), es decir, lo que muestra una fila. No
  entra en las subcarpetas.
- `FileSystemWatcher` informa con excepciones lo que aquí son resultados (carpeta inexistente, acceso denegado, sin
  instancias de inotify). Se traducen a casos en una sola frontera, como hace el ADR 0043 con SharpCompress.
- **Medido en macOS:**
  - armar la vigilancia cuesta 2,6 ms la primera vez y menos de 1 ms después;
  - el aviso llega 12–21 ms después del cambio;
  - borrar la carpeta vigilada llega como `Error` (`DirectoryNotFoundException`).
- **Verificado** en macOS y en Linux arm64 (contenedor del SDK 11): pruebas de integración, incluido borrar la carpeta
  vigilada.

### 3. El panel

- **Vigila solo la carpeta que muestra, y solo mientras su pestaña está en pantalla.** Una pestaña de fondo no vigila
  nada, y al mostrarse se relee de todos modos (ADR 0041).
- **La vigilancia arranca en el pool, antes de leer la carpeta y en el mismo trabajo que la lista.** Ningún cambio cae
  entre el listado y la vigilancia, y el hilo de la interfaz no paga nada.
  - Arranque medido sin cambio: mediana de 676 ms antes y 664 ms después (16 corridas intercaladas de cada uno,
    `TEKIUM_EXIT_AFTER_FIRST_RENDER`, carpeta de 30 archivos recién creada).
- **Una ráfaga es un solo listado.** Se relee cuando pasan 250 ms sin avisos (un `git checkout`, un desempaquetado).
  Si los avisos no paran nunca (una descarga, un log), se relee igual después de 2 s o de 20 veces lo que tardó el
  último listado, lo que sea mayor. Así, releer ocupa como mucho el 5 % del tiempo.
- **Se relee como con Ctrl/⌘+R:** sin entrada en el historial, con el cursor y las marcas en sus nombres. Como el
  usuario no lo pidió, hay tres diferencias:
  - el listado completo llega de una vez, sin la primera vista con solo nombres (ADR 0012), cuyos tamaños y fechas
    parpadearían en cada relectura de una carpeta grande;
  - el cursor se toma cuando llega el listado, no cuando se pidió, así que moverlo mientras se lee no lo hace volver;
  - **la vista conserva su desplazamiento.** Quien está leyendo filas lejos del cursor no salta hacia él. La fila del
    cursor recibe igual el teclado: se trae a la vista, se enfoca y la vista vuelve atrás en el mismo paso, antes de
    dibujar. La lista mantiene viva una fila enfocada fuera de la vista, y la siguiente flecha sigue desde ella.
- **No se relee mientras el usuario está a mitad de algo que el listado desharía:** una navegación en curso o una
  búsqueda al teclear (ADR 0026). Se espera y se relee después.
- **Una ruta escrita en la barra y no enviada se conserva:** se relee igual y el texto vuelve a la barra. Esperar a que
  la envíe no servía: ni Esc ni salir de la barra la devuelven, y el panel dejaría de seguir cambios para siempre.
- **Cada relectura por un aviso arranca una vigilancia nueva.** El aviso pudo ser el fin de la anterior: si la carpeta
  se borra y se vuelve a crear con el mismo nombre (`rm -rf dist && mkdir dist`), la vigilancia vieja ya no avisa nada
  (medido).
- **Si la carpeta desapareció,** el panel sube a la más cercana que exista, como una pestaña restaurada (ADR 0041).

### 4. Las operaciones de la app

- **Mientras una operación pregunta algo, ningún panel vigila.** Toda pregunta pasa por `WindowPrompts`, que avisa al
  abrir y al cerrar. Varias operaciones leen la carpeta del panel después de la respuesta: el destino relativo de F5 y
  F6, el renombrado, la carpeta nueva. Si durante la pregunta el panel subiera a la carpeta padre porque la suya
  desapareció, la operación actuaría sobre otra carpeta. Al cerrar la pregunta, el panel relee una vez y averigua lo
  que pasó mientras tanto.
- **Mientras corre una operación de la cola, ningún panel vigila.** Al terminar, la operación relee los dos paneles,
  como siempre (ADR 0014), y esa relectura arranca la vigilancia nueva. Si la operación no relee nada (Probar
  archivos comprimidos, una pregunta cancelada), el panel relee una vez para volver a vigilar.
- **Por qué:**
  - sin la pausa, cada F5–F8 listaba cada panel dos veces (medido en la ventana real: 4 listados en lugar de 2);
  - una copia larga hacia la carpeta visible la releía cada 2 s;
  - en Windows, el handle abierto de la vigilancia podría impedir que la propia operación renombre o borre una carpeta
    superior (sin verificar).
- **Lo que cuesta:** mientras dura una copia o una subida larga, ningún panel sigue nada, aunque muestre una carpeta
  que la operación no toca. Lo hecho afuera aparece cuando la operación termina.
- **Queda un residuo en macOS (en Linux, exactamente 2 listados en cada corrida).** A veces la vigilancia nueva recibe el último cambio de la operación, y eso causa una
  relectura más por panel. FSEvents entrega con 10–20 ms de demora, y lo que todavía no procesó cuando se crea un
  stream llega al stream nuevo. **No se descarta:** ignorar avisos durante un rato abriría una ventana en la que un
  cambio real se pierde, y en un gestor de archivos eso es un error de corrección, no un costo.

### 5. Lo que cuesta

- En macOS, `FileSystemWatcher` de .NET abre un stream de FSEvents recursivo y filtra en código administrado. Por eso
  vigilar `~` o `/` paga por toda la actividad que haya debajo. Medido:
  - 16 000 creaciones y borrados en `~/…/a/b/c` cuestan ~90 ms de CPU (unos 5–6 µs por evento) y no producen ningún
    aviso;
  - en reposo, durante 30 s: vigilando `/`, 37 ms de CPU (~0,12 % de un núcleo); vigilando `~`, 12 ms; sin vigilar,
    1 ms.
- Si llegara a molestar, el adaptador puede pasar a un stream de FSEvents propio con `LibraryImport`, detrás del mismo
  contrato y sin tocar el panel.

## Fuera de alcance

- **Archivos comprimidos:** se releen al volver a ellos. Vigilar el archivo que los contiene es otro paso.
- **SFTP:** el protocolo no avisa, y sondear costaría idas y vueltas por la red. Sigue Ctrl/⌘+R.
- **Búsqueda indexada (M7):** vigilar todo el disco y reconciliar tras perder eventos es trabajo de `IFileIndex`, no de
  un panel.

## Windows

Lo que se vio en la CI (`windows-latest`), y las tres pruebas de `LocalDirectoryWatchTests` que allí se omiten por eso:

- **El caso del usuario funciona:** las pruebas del panel sobre el disco real pasan, también borrar la carpeta mostrada
  y crearla otra vez.
- **Un archivo que crece puede no avisarse a tiempo.** ReadDirectoryChangesW informa un tamaño nuevo cuando la caché lo
  escribe al disco: un log que crece puede verse con su tamaño viejo hasta el siguiente aviso o Ctrl+R.
- **Borrar la carpeta vigilada no siempre se avisa** a nivel del watcher (la prueba aislada no recibió nada en 10 s),
  aunque en la del panel sí se siguió. Si no llega, el panel queda en la carpeta borrada hasta Ctrl+R.
- **Escribir dentro de una subcarpeta sí se avisa** (cambia la hora de la subcarpeta): una relectura de más, inofensiva.

## Sin verificar

- **Windows**, en lo que la CI no prueba:
  - el handle de una carpeta vigilada podría impedir renombrar o borrar una carpeta superior desde otro programa, o
    expulsar la unidad;
  - un desbordamiento del búfer (8 KB) llega como `Error` y se relee, lo cual es correcto.
- **Unidades de red:** SMB y NFS pueden no avisar. Queda como antes: Ctrl/⌘+R.
- **Límites de inotify:** si se agotan (`fs.inotify.max_user_instances`, 128 por defecto en muchas distribuciones), el
  resultado es `Failed`. El panel se muestra igual, sin seguir los cambios, y lo anota en el log.

## Pruebas

- **`FileSystem.Tests`** (`LocalDirectoryWatchTests`), con el sistema real: borrar, crear y agrandar un archivo;
  borrar la carpeta vigilada; nada desde dentro de una subcarpeta ni después de liberar la vigilancia; carpeta
  inexistente y archivo.
- **`App.Tests`:**
  - `PanelWatchTests`, con un proveedor guionado: la vigilancia de la carga temprana del arranque; una ráfaga es un
    listado; una ráfaga sin pausa se lista igual; cursor y marcas; carpeta borrada; pestaña fuera de pantalla; ruta a
    medio escribir; pausa de las operaciones; vigilancia nueva por relectura.
  - `LocalWatchTests`, sobre el disco real: el caso del usuario (`rm` de dos archivos desde un proceso aparte); un
    cambio da uno o dos listados; carpeta borrada y creada otra vez; carpeta borrada.
  - `FollowWindowTests`, en la ventana real: la vista no se mueve y la flecha sigue funcionando; durante F7 nadie
    vigila, y después los dos paneles sí; con la pregunta de Mayús+F6 abierta, la carpeta borrada no mueve el panel, y
    al cerrarla el panel sube a la carpeta padre.
- Las cuatro clases pasan también en Linux arm64 (contenedor), donde F7 da exactamente 2 listados.
- Una pestaña que vuelve a pantalla mientras sigue un listado empezado fuera de ella queda sin vigilancia hasta su
  próxima relectura. Es un caso raro y se deja así: reintentar cuando la vigilancia falla podría entrar en un ciclo.
