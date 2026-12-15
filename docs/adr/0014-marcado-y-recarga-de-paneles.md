# 0014 — Marcado de entradas y recarga de paneles

**Estado:** aceptada · 2026-12-02 · M3

## Contexto
Las operaciones de M3 actúan sobre varias entradas a la vez. Hasta M2 el panel tenía solo un cursor. Después de una
operación los dos paneles tienen que mostrar el disco tal como quedó, sin perder el lugar del usuario.

## Decisión

### Marcado
- El panel guarda los **nombres** marcados (ordinal), no índices: el orden y el filtro cambian los índices, el nombre no.
- **Una operación actúa sobre lo marcado o, si no hay nada marcado, sobre la fila del cursor.** `..` nunca se marca
  ni es objetivo. La selección se toma en el momento de la tecla, en el orden de la vista.
- **Nunca se actúa sobre lo que el usuario no ve.** Una marca cuya entrada deja de verse (se fue del disco, la oculta
  el filtro o el interruptor de ocultos) se descarta. Si la entrada vuelve a verse, vuelve sin marca.
- Navegar a otra carpeta borra las marcas; recargar la misma las conserva donde sus entradas siguen.
- **Copiar y mover desmarcan cada entrada en cuanto termina** (2026-12-14), no al final de toda la operación: el motor
  avisa por cada origen terminado (`IOperationObserver.SourceDone`), con todo lo que contiene, y el panel la desmarca.
  Una carpeta se desmarca solo si todo lo de adentro se copió. Lo que falló, se omitió o quedó sin hacer por cancelar
  **sigue marcado**, listo para reintentar, como en Total Commander. Los avisos que aún no se aplicaron al terminar la
  operación se aplican antes de cerrarla: el último no se pierde detrás de la finalización.
- Teclas: **Insert** marca y baja (como en otros commanders); **Shift+↓/↑** marca y mueve, porque los teclados de Mac no
  tienen Insert; **Espacio** marca sin moverse. Ninguna actúa dentro de un cuadro de texto.
- Las marcas se recortan en una pasada sobre la vista, comparando el nombre como span contra el conjunto (búsqueda
  alternativa de `HashSet`): ninguna cadena por fila, también con 100 000 entradas marcadas.
- Una fila marcada usa el color de destino (`TcTarget`) en seminegrita; el estado muestra "N seleccionados" con
  pluralización CLDR.

### Recarga
- `ReloadAsync` vuelve a listar la carpeta actual **sin entrada de historial**. El cursor queda en el nombre pedido
  (después de F7, la carpeta nueva), o si no en el mismo nombre, o si ese nombre ya no está, en la misma posición.
- Cada panel recarga **su propia** ruta actual, no la de la operación.

### Operaciones desde la ventana
- `OperationsViewModel` traduce F5 (copiar), F6 (mover), F7 (carpeta nueva), F8 (papelera), Shift+F8 (borrado
  definitivo) y Ctrl/Cmd+Z (deshacer) en pedidos a la cola. Siempre del panel activo hacia el otro. Ninguna tecla actúa
  dentro de un cuadro de texto.
- Las preguntas pasan por `IOperationPrompts`: la ventana las implementa con diálogos y las pruebas con un guion. Así
  todo el flujo (destino, conflictos, confirmaciones, informe) se prueba sin interfaz.
- El destino que se escribe se verifica antes de encolar: debe ser una ruta **absoluta** a una carpeta existente (un
  enlace a una carpeta vale). Una ruta relativa se resolvería contra el directorio de trabajo del proceso, un lugar que
  el usuario no ve. Si no vale, se vuelve a preguntar con el motivo. La verificación corre en el pool: el proveedor
  local hace `stat` en línea y un montaje caído no debe congelar la ventana.
- Si F8 encuentra entradas en un volumen sin papelera, ofrece el borrado definitivo **solo para esas**, con la
  confirmación fuerte de Shift+F8. Si se rechaza, quedan en el informe.
- El informe lista fallos, omisiones (salvo las que eligió el usuario) y cambios que deshacer no pudo revertir, una
  línea por entrada. Cada motivo tiene su texto en el catálogo. Los errores son una union y su `switch` es exhaustivo:
  un caso nuevo no compila sin mensaje. Los motivos de omisión y de "no deshacible" son enums, que el compilador no
  verifica: una prueba recorre todos sus valores.
- El progreso llega por `Dispatcher.Post` y se descarta si la operación ya terminó en el hilo de UI, así una
  actualización tardía no reaparece después del final.
- **Un solo diálogo para todas las preguntas** (`DialogWindow` sobre `DialogViewModel`): mensaje, líneas, texto
  opcional, casilla opcional y una fila de opciones. Así todas se comportan igual: Enter pulsa la opción por defecto,
  Esc la de cancelar, la fila se alinea al final y se ajusta en varias líneas si una traducción es larga, y el diálogo
  hereda la dirección de lectura de la ventana. Cerrarlo de cualquier otra forma equivale a cancelar.
- **Enter nunca borra definitivamente.** En Shift+F8, en el borrado ofrecido por falta de papelera y al salir con una
  operación en curso, la opción por defecto es Cancelar; la que pierde datos se muestra como peligrosa y exige un clic.
  Enviar a la papelera, que se deshace, sí se confirma con Enter. En un conflicto, Enter omite (no pierde nada).
- Qué dice cada pregunta y qué opción toman Enter y Esc vive en `OperationDialogs`, aparte de la ventana; el destino
  sugerido llega seleccionado, así que escribir lo reemplaza y Enter lo conserva.
- **Una pregunta a la vez.** Si llega un conflicto mientras el usuario escribe un destino, espera a que ese diálogo se
  cierre: un Enter nunca responde una pregunta que no se leyó. Una pregunta en espera cuya operación se canceló no se
  muestra.
- El informe es una lista virtualizada: una copia masiva denegada informa una línea por entrada, decenas de miles.
- El progreso se muestra en una franja sobre las teclas de función, solo mientras hay una operación, con su botón
  Cancelar.
- **Qué dice la franja** (2026-12-14). Debajo del título, en una fila propia para que su largo no mueva la barra:
  entradas hechas de cuántas y, si la operación cuenta bytes, «3.2 GB de 9.7 GB · 38 MB/s · Quedan 3 minutos». La
  velocidad (`TransferRate`, en `Core`) es un promedio simple los primeros 3 s, sin mostrarse, y después una media
  móvil exponencial con constante de 4 s: olvida en segundos el arranque a velocidad de memoria que da la caché de
  escritura de un USB y un disco que se detuvo un rato. Se mide contra el reloj del motor (`OperationProgress.Elapsed`),
  no contra cuándo llega el aviso a la UI, y ese tiempo **no incluye lo que el usuario tarda en responder un
  conflicto**: el motor lo descuenta, porque no dice nada de lo rápido que copia. No se adivinan pausas por huecos entre
  avisos: en un enlace lento cada búfer tarda segundos y sería pausa siempre. Cada operación tiene su medición. La
  velocidad y el tiempo restante cambian en pantalla una vez por segundo, no con cada aviso, para que no parpadeen. El tiempo restante se redondea hacia arriba (de
  a 5 s bajo un minuto, luego minutos, luego horas y minutos) y pasa por plurales CLDR; las partes se unen con la clave
  `progress.join`, así el traductor elige el separador. Sin bytes (borrar, papelera) queda como antes. Pendiente
  conocido: mover dentro del mismo volumen avanza archivos enteros por renombre, así que una mudanza larga muestra una
  velocidad de renombres, no de datos.
- **Barra del archivo actual**: delgada y en tono apagado, bajo la total, con su fila siempre reservada para que la franja no cambie de
  alto. Solo si se copia un archivo a la vez (con varios en paralelo, ADR 0024, sus bytes no se distinguen y el motor
  no la informa), si el archivo tiene al menos 32 MiB (uno menor solo destellaría) y si no es toda la operación (la
  barra total ya lo es).
- **Cerrar con una operación en curso** pregunta. Si se confirma, se cancela la operación en curso y todas las que
  esperan (`OperationQueue.CancelAll`), y la ventana cierra cuando se detuvieron: cada entrada en curso se limpia, así
  que no queda ningún archivo a medio escribir. Un conflicto que llega mientras se cierra se responde Cancelar, y uno
  que ya estaba abierto se responde Cancelar al cancelar (el diálogo recibe el token y debe cerrarse). No se
  recarga ni se informa nada después de confirmar el cierre. Pedir cerrar otra vez mientras se pregunta o se espera no
  abre un segundo diálogo. Por defecto (Enter) la operación sigue.
- Pendiente conocido: tras confirmar el cierre, la ventana espera a que la E/S se detenga, sin límite de tiempo; un
  montaje caído la mantendría abierta. Y el título del progreso se fija al encolar: cambiar de idioma a mitad de una
  operación lo deja en el idioma anterior hasta la siguiente.

## Consecuencias
- El conjunto de marcas cuesta memoria proporcional a lo marcado, no a la carpeta.
- Cambiar el filtro puede quitar marcas: es intencional y lo cubre una prueba.
