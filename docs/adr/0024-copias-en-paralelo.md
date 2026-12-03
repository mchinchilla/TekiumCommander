# 0024 — Varios archivos a la vez dentro de una operación

**Estado:** aceptado e implementado · 2026-12-02 · M5

## Contexto

El motor copia un archivo tras otro (ADR 0013), y la cola ejecuta una operación tras otra (D6). En disco local la
serie no cuesta: cada llamada es una llamada al sistema. Por SFTP cada llamada es al menos una ida y vuelta.

Tras ADR 0023 §5 a §8:
- subir un archivo pequeño cuesta 19 peticiones en serie, casi todas necesarias (0023 §8, fijado en un test);
- a +50 ms, 100 archivos de 4 KB tardan 105,7 s, y OpenSSH 16,8 s (6,3×).

OpenSSH también copia en serie, pero con unas 3 peticiones por archivo. Lo que queda es la serie misma.

Hay evidencia de que varias peticiones a la vez sobre una conexión rinden: resolver 1 000 enlaces de a 32 bajó de
110,9 s a 4,4 s (0023 §7).

## Decisión propuesta

**Dentro de una operación, hasta N archivos a la vez cuando uno de los extremos gana con ello.** La cola no cambia:
sigue siendo una operación a la vez (D6).

### 1. Cuántos a la vez

Un solo número mezclaría dos cosas: lo que un proveedor **tolera** y lo que **gana**. Con "el mínimo de ambos", copiar
de local a SFTP daría mín(1, 16) = 1, justo el caso medido. Por eso son dos miembros nuevos de
`IFileSystemProvider`, con implementación por defecto:

| Miembro | Por defecto | Significado |
|---|---|---|
| `int MaxConcurrentTransfers` | 1 | Cuántas transferencias de archivo tolera a la vez. **Declarar más de 1 es una promesa de que el proveedor es seguro con llamadas concurrentes.** |
| `bool GainsFromConcurrentTransfers` | `false` | Cada llamada paga latencia (red), así que solaparlas acorta el total. |

El ancho de una operación es:
- **1** si ningún extremo gana con ello;
- si alguno gana, **mín(tolera el origen, tolera el destino, 16)**.

Declaraciones previstas:

| Proveedor | Tolera | Gana | Por qué |
|---|---:|---|---|
| Local | 16 | no | Llamadas al sistema sin estado: local → local queda en 1, como hoy. |
| SFTP | 16 | sí | Peticiones simultáneas sobre la conexión, ya usadas al listar enlaces. |
| Zip, tar | 1 | no | Su lectura no se ha revisado para concurrencia. |
| Plugins existentes | 1 | no | Por defecto: un plugin 0.6 recompilado no cambia de comportamiento. |

Así, local → SFTP y SFTP → local van a 16; zip → SFTP va a 1.

El tope se fijó en 16 midiendo (paso 4); la propuesta partía de 8 como estimación. Son miembros nuevos de un tipo público, así que
el contrato pasa a **0.7** (`Minor` exacto mientras `Major` sea 0, ADR 0015).

### 2. Cómo se recorre

- **Un solo recorrido**, como hoy. Las carpetas se procesan en el recorrido, en orden: crear o fusionar la carpeta
  destino, listar sus hijos, bajar.
- **Cada archivo** toma una plaza de un semáforo común a la operación, de ancho N, y corre como tarea propia. Lleva su
  ciclo completo: comprobación previa (`resolve`/`stat`), conflicto, copia, `rename` a su lugar y registro.
- **Cada carpeta espera a sus archivos** antes de terminar. Una mudanza borra la carpeta de origen solo después, y
  `complete` se calcula con todos los resultados.
- **Sin interbloqueos:** el recorrido nunca tiene una plaza, y una tarea de archivo tiene una sola y no espera a otra.
- **Ancho 1 es el mismo camino de código**, no una segunda implementación: cada archivo se espera donde empieza, así
  que nada se solapa con él, ni siquiera la carpeta siguiente del recorrido. Toda la suite existente lo cubre.
- **Por encima de 1**, las llamadas del propio recorrido (crear una carpeta, listarla) van junto a los archivos en
  vuelo: un proveedor que declara tolerar N recibe hasta N archivos más el recorrido.

### 3. Lo que comparten las tareas

`OperationContext` hoy no es seguro entre hilos ("una operación a la vez lo usa"). Pasa a proteger con un `Lock` sus
contadores, el informe, el registro de deshacer y el aviso de progreso.

- **Registro de deshacer.** El orden que importa es el de dependencia, y se conserva:
  - una carpeta creada entra al registro antes de despachar sus hijos;
  - un archivo entra al terminar;
  - en una mudanza, el borrado del origen entra después de esperar a los hijos.

  Entre archivos hermanos el orden es el de terminación; son independientes entre sí. **El deshacer sigue siendo en
  serie**, hacia atrás.
- **Informe.** `Failed` y `Skipped` quedan en orden de terminación, no de recorrido. Ningún test accede al informe por
  posición (revisado con búsqueda); el paso 1 lo confirma con la suite.
- **Progreso.** `Current` es el último archivo que empezó. Los contadores de archivos y bytes son la suma de todos.

### 4. Preguntas

- **Una a la vez.** `DecideAsync` pasa detrás de un candado asíncrono. Una respuesta "para todos" se aplica a las que
  esperan, sin preguntar de nuevo, porque la política se consulta ya dentro del candado.
- **Orden de llegada.** Se pregunta en el orden en que las tareas llegan al candado, no en el del recorrido.
- **Los demás archivos siguen copiando** mientras una pregunta está abierta.
- **Responder "cancelar"** detiene la operación como cualquier parada (§5).

### 5. Paradas y fallos

- **Una parada** (cancelación del usuario, "cancelar" en una pregunta, o el primer `Unavailable`) cancela el token
  común. El recorrido deja de despachar y espera a las tareas en vuelo antes de `Finish`.
- **Cada tarea en vuelo** ve la cancelación y termina. Su temporal lo borra `StreamedCopy`, que borra el destino
  parcial ante cualquier resultado que no sea `Copied`, sin cancelación. Con N en vuelo hay hasta N borrados; con la
  conexión perdida fallan al instante y quedan los temporales ocultos de siempre (`.tekium-*.part`).
- **Varios `Unavailable` a la vez:** solo el primero entra al informe y marca `Interrupted`. Los siguientes son la
  misma caída y se tratan como cancelados, igual que hoy los archivos que el recorrido ya no alcanza.
- **Retirar la conexión tras una escritura rechazada** (0023 §5):
  - Hoy la cierra al momento. Con 8 en vuelo, los otros 7 terminarían como conexión perdida e interrumpirían la
    operación: un disco lleno se informaría como caída.
  - Propuesta: `SftpSessions` cuenta los usos en curso de cada conexión. Retirar deja de entregarla a llamadas nuevas
    al instante, y la cierra **cuando queda inactiva**.
  - Si el handle rechazado era el último préstamo, espera ese cierre, así la copia siguiente encuentra el espacio
    libre. Si quedan otros préstamos, no espera: sus dueños pueden estar esperándolo a él (en una copia dentro del
    mismo servidor, el lector se cierra después del escritor). El espacio queda libre cuando terminan.
  - Los archivos hermanos, probablemente sobre el mismo disco lleno, terminan con su propio `Failed`.

### 6. El presupuesto de escrituras en vuelo pasa a ser por conexión

Hoy cada subida tiene su propio límite de 1 MB (0023 §5). Con 8 subidas habría 8 MB en vuelo en una conexión, que se
vacían 8 veces más despacio por subida. El umbral de "enlace lento tomado por detenido" subiría de ~35 KB/s a
~280 KB/s.

Propuesta: **un presupuesto de 1 MB por conexión**, repartido entre sus subidas:
- **Toma y devolución:** cada `UploadSource` toma bytes del presupuesto al enviar y los devuelve al confirmarse.
- **Al terminar por cualquier causa,** la subida devuelve lo que aún tenía. Una escritura rechazada nunca se confirma,
  así que sin esta regla su parte se perdería para siempre.
- **La barrera** sigue siendo de cada subida, sobre su propio parcial. Es válida: todas comparten un canal SFTP y el
  servidor responde en orden.
- **Esperar presupuesto no tiene paciencia propia:** a quien lo tiene lo acota su barrera. Si el servidor se detiene,
  esas barreras vencen, sus subidas terminan y devuelven su parte.

El umbral de enlace lento queda donde está. Los archivos grandes ganan poco con el paralelismo, porque los limita el
ancho de banda y no la latencia. Los pequeños casi no ocupan presupuesto.

## Plan de pruebas

**Motor, test primero, con el sistema de archivos en memoria:**
- **Puertas, no esperas:** la memoria gana un modo en que cada `CreateFileAsync` espera una puerta que el test abre. Se
  afirma el **pico de concurrencia** (llega a N, nunca pasa de N), no tiempos.
- **Registro:** copiar y mover un árbol de varias carpetas a ancho 8, deshacer, y queda como estaba. Incluye una
  mudanza en la que un hijo falla: la carpeta de origen se conserva.
- **Preguntas:** con varios conflictos simultáneos, se pregunta una a la vez. "Para todos" deja de preguntar a las que
  esperaban. "Cancelar" detiene a las demás sin dejar temporales.
- **Paradas:** un `Unavailable` con 8 en vuelo da un solo `Failed`, termina `Interrupted` y no deja temporales.
  También la cancelación del usuario con 8 en vuelo.
- **Ancho:** local → local va a 1, local ↔ SFTP a 8, zip → SFTP a 1, y un proveedor sin declarar a 1.

**SFTP contra OpenSSH:**
- Las 19 peticiones por archivo no cambian (el test fijado de 0023 §8).
- Disco lleno con varios en vuelo: el archivo que no cabe da `Failed`, no `ConnectionLost`, y la copia siguiente cabe.
- Teoría de caídas y servidor congelado con varios archivos en vuelo: siempre un resultado, dentro del límite.
- Presupuesto por conexión: con varias subidas, lo enviado sin confirmar en la conexión nunca pasa de 1 MB. Se
  instrumenta `UploadSource`.

**Medición:**
- `--phase small` y `--phase big` a +50 ms y a +0 ms.
- `Copy1GB` local no cambia: local → local queda en 1.

## Resultado

La propuesta estimaba unos 15 s con ancho 8. Se midieron 14,5 s, y el tope quedó en 16 (paso 4): 8,1 s, la mitad de
lo que tarda OpenSSH.

## Alternativas descartadas

- **Varias operaciones a la vez en la cola:** no ayuda a una operación grande, y rompe D6 (orden y deshacer por
  operación).
- **Un ancho fijo en el motor según el esquema** ("si no es `file`, 8"): el motor no debe saber qué esquema es
  remoto. Un plugin de archivo comprimido no es remoto, y uno de nube sí.
- **Comprobaciones previas en serie y solo los datos en paralelo:** las preguntas saldrían en orden de recorrido, pero
  cada archivo seguiría pagando 2 idas y vueltas en serie (unos 11 s para 100 archivos) antes de despachar.
- **Quitar idas y vueltas por archivo en lugar de solapar:** ya se hizo lo posible (0023 §6 y §8). Lo que queda lo
  exigen SSH.NET (`realpath`) o el contrato.

## Consecuencias

- Contrato 0.7: dos miembros con implementación por defecto. Un plugin 0.6 debe recompilarse, sin cambiar código.
- `OperationContext` pasa a ser seguro entre hilos; el resto del motor no comparte estado nuevo.
- Las preguntas pueden llegar en un orden distinto al del recorrido.
- El informe queda en orden de terminación.
- `SftpSessions` cuenta los usos en curso por conexión, y el presupuesto de subida pasa a ser por conexión.

## Orden de implementación (un commit por paso)

1. Motor: ancho, semáforo, contexto seguro, preguntas tras un candado, paradas. Tests en memoria. El ancho queda en 1
   para todos, así que no cambia el comportamiento.
2. Contrato 0.7 y las declaraciones: local, archivos comprimidos y SFTP.
3. SFTP: presupuesto por conexión y retiro al quedar inactiva. Tests contra OpenSSH.
4. Medición y ancho final. Se actualizan este ADR y PLAN.

## Paso 1: hecho

- `TransferWalker` recibe el ancho; `OperationRunner` lo pasa, y por ahora vale 1 para todos.
- `OperationContext`:
  - contadores, informe, registro y progreso cambian bajo un `Lock`; el registro pasa por `Record` y `RecordLost`;
  - `Stop()` cancela **fuera** del candado, porque los callbacks del token corren en quien cancela;
  - las preguntas esperan su turno sin cancelación: la pregunta abierta termina con la parada, y entonces las que
    esperaban ven el token cancelado y responden "cancelar" sin preguntar.
- Un archivo que se detiene (cancelación o "cancelar") detiene la operación entera.
- A ancho 1, `StartAsync` espera al archivo antes de devolver. La primera versión lo dejaba en vuelo y seguía con la
  carpeta siguiente: un proveedor de ancho 1 recibía dos llamadas a la vez. Los proveedores en memoria y de archivos
  comprimidos responden en el acto, así que la suite no lo veía; ahora lo cubre un test con puerta.
- Varios archivos con el mismo nombre de destino a la vez: cada comprobación previa ve el nombre libre y el `rename`
  que nunca reemplaza decide. Probado con "renombrar para todos" (cada uno con su nombre) y "omitir" (una pregunta por
  perdedor).
- Pruebas en `ParallelTests`, con puertas en `MemoryFileSystem` (`CreateGate`, `PeakCreates`) y nunca esperas de
  tiempo. Cada una se verificó con una mutación que la pone en rojo, salvo la comprobación del token en el bucle de
  raíces: es redundante con la de después de tomar la plaza.

## Paso 2: hecho

- Contrato **0.7**: `MaxConcurrentTransfers` (por defecto 1) y `GainsFromConcurrentTransfers` (por defecto `false`) en
  `IFileSystemProvider`, con implementación por defecto.
- `TransferWidth.Of` aplica la regla de §1 con tope 8 (16 tras el paso 4) y calcula el ancho cuando las raíces ya están resueltas. Un test
  puede forzar el ancho; si no lo hace, el motor lo toma de los proveedores.
- **Declaraciones:**
  - local tolera 16 y no gana, así que local → local sigue en 1;
  - los archivos comprimidos y los plugins existentes quedan con el valor por defecto;
  - **SFTP tolera 8 pero todavía no declara que gana.** Si lo declarara ahora, local ↔ SFTP iría a 8 antes de los
    arreglos del paso 3: una escritura rechazada cerraría la conexión con otras subidas en vuelo, y el límite seguiría
    siendo por subida. El paso 3 lo activa junto con esos arreglos.
- Pruebas en `TransferWidthTests`:
  - la regla: ningún extremo gana, uno gana, uno tolera 1, el tope, y un proveedor que no declara nada;
  - local → local va a 1;
  - el motor, sin ancho forzado, llega a 8 con proveedores que lo permiten.

## Paso 3: hecho

- **Préstamos.** Cada llamada SFTP toma un `SessionLease` de `SftpSessions.LeaseAsync` y lo suelta al terminar; un
  handle de lectura o escritura conserva el suyo hasta cerrarse.
  - `SessionLease.RetireAsync` retira la conexión y suelta el préstamo en un solo paso. La conexión deja de entregarse
    al instante y se cierra cuando se suelta el último préstamo. Solo espera el cierre si fue el último préstamo.
  - La primera versión esperaba siempre, y una copia dentro del mismo servidor hacia un disco lleno se colgaba: el
    lector del mismo archivo comparte la conexión y se cierra recién después del escritor. Lo cubre un test.
  - Una conexión perdida se sigue cerrando al momento.
  - Al apagar, se cierran también las conexiones que esperaban retirarse.
- **Presupuesto por conexión.** `UploadBudget`, de 1 MB, lo comparten todas las subidas de la conexión.
  - `UploadSource` toma antes de enviar y devuelve con cada confirmación. Al cerrarse devuelve lo que aún tenía fuera.
  - Si esa subida no tiene nada propio fuera, espera sin barrera.
  - Si tiene, y nada vuelve en 1 s, usa su barrera como antes. Si la barrera muestra un rechazo, toma sin esperar,
    para que SSH.NET lance el error.
  - La espera usa un temporizador cancelable, no `TimeoutException`.
- **SFTP declara que gana** con el paralelismo: local ↔ SFTP va a 8.
- **Detalle de carga:** el registro de usos va indexado por `object`. Un campo de un tipo genérico sobre `SftpClient`
  cargaba SSH.NET al registrar el plugin, y SSH.NET debe cargarse recién con la primera conexión (lo comprueba
  `SftpPluginTests`).
- **Pruebas contra OpenSSH:**
  - disco lleno con tres subidas al lado: confirman sobre la misma conexión, y el espacio del rechazado queda libre
    cuando terminan;
  - en el motor, la copia de un archivo grande y seis pequeños a un disco que se llena termina `Completed`, con un
    solo `Failed` (no `ConnectionLost`) y los seis pequeños copiados;
  - cuatro subidas a la vez nunca superan 1 MB en vuelo en la conexión;
  - un servidor congelado termina las cuatro subidas como conexión perdida dentro del límite;
  - el ancho local ↔ SFTP es 8.

  Mutaciones: cerrar al retirar sin esperar los préstamos rompe los dos tests de disco lleno, y un presupuesto por
  subida rompe el de presupuesto y el de servidor congelado. Los tests de disco lleno borran su carpeta al terminar,
  porque el disco de 1 MB es compartido por la clase.
- **SSH.NET lanza `NullReferenceException`** desde su subida cuando la conexión se libera mientras otras subidas
  siguen en ella (una conexión perdida se cierra al momento). `SftpFailure` lo trata como conexión perdida solo si el
  cliente ya no está conectado, igual que su `InvalidOperationException`. Lo encontró el test de servidor perdido con
  varios archivos en vuelo.
- **Más pruebas:** bajar 40 archivos a la vez con su contenido, y servidor perdido con archivos en vuelo en el motor
  (una sola caída, `Interrupted`).
- **Sin test propio:** que una subida devuelva su parte al cerrarse tras un rechazo. Una subida hermana que ya escribió
  todo no necesita presupuesto, y la conexión retirada no recibe subidas nuevas.
- **Después del paso 3:** `UploadBudget` creaba una señal nueva por cada escritura confirmada (32 000 por GB). Ahora
  la crea solo si alguien la espera. Sin latencia, subir 1 GB pasó de 5,1 s a 4,9 s, a la par de OpenSSH.

## Paso 4: hecho

Medido con `SftpWan`, la opción nueva `--width N` (fuerza el ancho) y `--phase small`. Release, macOS, Docker en
loopback, 3 rondas, mediana:

| Ancho | 100 × 4 KB a +50 ms | a +0 ms |
|---:|---:|---:|
| 1 | 105,6 s | — |
| 4 | 26,9 s | — |
| 8 | 14,5 s | 146 ms |
| **16** | **8,1 s** | **111 ms** |
| 32 | 5,2 s | — |
| OpenSSH `sftp` | 16,7 s | 85 ms |

- **Tope 16**, y SFTP declara tolerar 16. Escala casi lineal hasta 16. De 16 a 32 se ganan 2,9 s, contra 6,4 s de 8 a
  16, y el servidor tendría el doble de archivos abiertos a la vez.
- **Local → local sigue en 1:** local no gana con el paralelismo. `Copy1GB` no cambia.
- **Archivos grandes** (1 GB, un solo archivo, no depende del ancho):

  | | Antes del paso 3 | Ahora | OpenSSH |
  |---|---:|---:|---:|
  | Subir a +50 ms | 56,3 s | 57,7 s | 28,8 s |
  | Subir a +0 ms | 4,7 s | 4,9 s | 4,9 s |
  | Bajar a +50 ms | 21,8 s | 22,0 s | 34,0 s |

  A +50 ms, subir quedó alrededor de un 2,5 % más lento, de forma consistente en tres corridas. La causa probable es
  la espera por el presupuesto compartido: con un solo archivo despierta por una señal y ya no por un semáforo. Sigue
  limitado por el tope de 1 MB en vuelo (ADR 0023 §5), que es la decisión que manda ahí.
- **Listados**, sin cambios: 10 000 entradas en 5,9 s (OpenSSH 6,1 s) y 1 000 enlaces en 4,4 s (OpenSSH 0,9 s, que no
  resuelve a dónde lleva cada enlace).
