# 0057 — Espacio mide la carpeta, y Alt+Mayús+Intro todas, como en Total Commander

**Estado:** aceptada · 2026-12-08 · M6

## Contexto

El usuario lo pidió así: Espacio e Insert ya marcaban «como Total Commander, perfecto», con una diferencia: Espacio
no calculaba el tamaño de la carpeta.

En Total Commander:

- Espacio sobre una carpeta la marca o la desmarca, y además suma lo que contiene. El resultado aparece en la columna
  Tamaño y en el resumen de lo marcado.
- Insert solo marca.

Sin eso, para saber cuánto ocupa lo que se va a copiar hay que abrir cada carpeta o esperar al diálogo de progreso.

## Decisión

### 1. Las teclas

- **Espacio** marca o desmarca la fila del cursor, como antes (ADR 0014). Si es una carpeta aún sin medir, además la
  mide en segundo plano.
  - Desmarcar también mide, igual que en Total Commander: el tamaño queda a la vista.
  - Una carpeta ya medida, o que se está midiendo, no se vuelve a recorrer.
- **Insert** y **Mayús+flechas** solo marcan, como en Total Commander. Así se marcan carpetas grandes sin
  recorrerlas.
- La búsqueda al teclear no cambia: mientras se escribe un nombre, Espacio es parte del nombre (ADR 0026).
- **Alt+Mayús+Intro** (Opción+Mayús+Intro en un teclado Mac), como en Total Commander, mide todas las carpetas que la
  vista muestra y aún no tienen tamaño. No marca ni desmarca nada.
  - Las mide una tras otra, en el orden en que se ven, y cada tamaño aparece al llegar. Así un servidor recibe un solo
    recorrido a la vez.
  - Deja fuera los enlaces a carpetas, porque su contenido está en otra parte. Espacio sí mide uno si se le pide.
  - Ir a otra carpeta, o relistarla a propósito, detiene las que faltan.

### 2. El recorrido: `FolderSizer`, en Operations

- **Funciona en cualquier sistema de archivos:** disco, servidor SFTP, dentro de un archivo comprimido. Usa solo
  `IFileSystemProvider.ListAsync`.
- **Lista cada carpeta una vez y la suelta.** Solo una subcarpeta crea algo (su ruta); un archivo no crea nada
  (invariante 4). `Walk.CountAsync`, el de los totales del progreso, crea un objeto por entrada, por eso no se reutiliza.
- **Los enlaces no se siguen ni se cuentan.** Un enlace a una carpeta superior no puede dar vueltas, y uno a un archivo
  grande no suma lo que no está en la carpeta. Es lo mismo que hace la copia con ellos.
- **Una carpeta que no se puede leer** (sin permiso, borrada a mitad, conexión perdida) no detiene la suma:
  - se cuenta como no leída y lo demás sigue;
  - la columna muestra el tamaño como mínimo, «≥ 1.2 GB».
  - Un listado incompleto suma lo leído y también cuenta como no leído.
- **El resultado es una union** (invariante 14): `FolderSize(Bytes, Files, Folders, Unread)` o `FolderSizeCancelled`.
  Cancelar es una respuesta, no una excepción (invariante 3).

### 3. Dónde se ve

- **En la columna Tamaño de la carpeta,** que antes quedaba en blanco. Se usan las mismas unidades que los archivos.
- **En el resumen de lo marcado:** «3 selected, 1.2 GB», que suma los archivos marcados y las carpetas marcadas ya
  medidas.
  - Si alguna carpeta marcada no tiene tamaño todavía (marcada con Insert, o aún midiéndose), el resumen dice solo
    «3 selected». Una suma parcial se leería como el total.
  - El cálculo es una pasada sobre la vista sin asignar, que para al encontrar todas las marcas.

### 4. Cuánto dura un tamaño

- **Solo en memoria y solo para la carpeta que se ve.** Nunca en disco: un tamaño viejo en un gestor de archivos es un
  error, no una optimización.
- **Se olvida y se cancela lo que esté en curso en tres casos:**
  - al ir a otra carpeta;
  - al listar la misma otra vez a propósito: Ctrl/⌘+R, el fin de una operación, una pestaña que vuelve a mostrarse;
  - al cerrar la pestaña.
  - Una medición que termina después no muestra nada.
- **El relistado por un cambio externo (ADR 0054) no lo olvida.** Ese aviso solo dice que cambió el contenido directo
  de la carpeta, y olvidarlo ahí borraría el tamaño recién pedido cada vez que, por ejemplo, una descarga escribe al
  lado.
  - Un cambio dentro de una subcarpeta no se vigila, así que el tamaño refleja el momento en que se pidió, como en
    Total Commander. Ctrl/⌘+R lo descarta.

## Lo que no hace

- **No ordena por el tamaño medido.** Ordenar por Tamaño usa lo que da el listado, como antes; el tamaño medido solo
  se muestra.
- **No muestra progreso mientras mide.** La columna queda en blanco hasta tener el resultado.

## Consecuencias

- **Rendimiento:** la fila de una carpeta consulta un diccionario vacío salvo que se haya medido algo. Listar 100 000
  entradas da 87,2 ms (`--only List100k`, carpeta recién creada), en línea con los ~92 ms del ADR 0011.

- **Catálogo:** 2 claves nuevas, `status.marked.size` (plural CLDR, invariante 9) y `size.at_least`, en `en` y `es`.
- **Pruebas:**
  - Operations: la suma a cualquier profundidad, los enlaces, una carpeta sin permiso y la cancelación, antes de
    empezar y a mitad del recorrido (5).
  - El sistema de archivos en memoria de las pruebas ahora registra los listados y puede fallarlos.
  - App (9):
    - Espacio marca y mide;
    - Espacio otra vez desmarca sin medir de nuevo;
    - Insert solo marca, y el resumen espera a que todas las carpetas tengan tamaño;
    - el tamaño mínimo «≥»;
    - relistar o ir a otra carpeta olvida el tamaño;
    - una medición que termina tarde no muestra nada;
    - medir todas: cada carpeta una vez, sin enlaces y sin marcar nada;
    - medir todas se detiene al ir a otra carpeta;
    - las teclas Espacio y Alt+Mayús+Intro reales en la ventana, con capturas.
