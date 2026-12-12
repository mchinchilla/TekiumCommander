# 0062 — Comparar dos archivos por contenido, byte a byte

**Estado:** aceptada · 2026-12-11 · fuera de los hitos

## Contexto

El usuario pidió dos funciones de Total Commander: comparar directorios y comparar archivos por contenido. Se acordó
este orden:

1. la comparación binaria;
2. la comparación de directorios, que marca las diferencias;
3. el visor de diferencias de texto.

Este ADR cubre solo el primer paso. La comparación de directorios «por contenido» y el visor de diferencias llamarán
a este mismo motor.

Tres hechos del código deciden el diseño:

- **`IReadHandle.ReadAsync` solo promete cero al final del archivo.** Un lector de SFTP o de un zip puede devolver
  menos bytes de los pedidos en cualquier punto. «Menos que lo pedido solo al final» lo promete `ReadAtAsync`, que es
  opcional.
- **`OperationReport` solo listaba errores.** Las operaciones no devolvían un resultado; «probar archivos»
  (ADR 0042 §5) deduce que todo está bien porque no hay líneas de error.
- **No se encontró un atajo de Total Commander para *Compare by content*.** Hasta donde se sabe, lo abre desde el
  menú Archivo; no se verificó en una instalación.

## Decisión

### 1. Un motor fuera de la cola

- `ContentComparer.CompareAsync` (en `Operations/Comparing`) recibe dos proveedores, dos rutas, un
  `IComparisonProgress` opcional y un token. No depende de `OperationContext`. Así la comparación de directorios
  podrá llamarlo para cada par.
- La respuesta es la union `ContentComparison`, con cinco casos:
  - `SameContent(Length)`;
  - `DifferentSize(LeftLength, RightLength)`;
  - `DifferentContent(Offset)`;
  - `ComparisonFailed(Path, ItemError)`;
  - `ComparisonCancelled`.
- Un fallo de lectura nunca se convierte en «distintos» (invariante 3). Dice qué archivo falló y por qué, y no
  afirma nada sobre el contenido.
- Sin cambios en `Abstractions`: el contrato de plugins sigue en 0.18.

### 2. Primero el tamaño

- Cada archivo se consulta con `StatAsync`. Si un tamaño es distinto, los archivos son distintos y **no se lee
  nada**: en SFTP, dos archivos de 4 GB se responden en dos idas y vueltas.
- El precio es no decir dónde empieza la diferencia cuando un archivo es el principio del otro. El visor de
  diferencias (paso 3) se encargará de eso.
- Un enlace se sigue con `ResolveAsync`, que solo ofrece un proveedor con escritura. En uno de solo lectura, un enlace
  es «no es un archivo».
- Un enlace a una carpeta, o una carpeta, también es «no es un archivo».
- El mismo archivo con el mismo proveedor dos veces da «idénticos» sin abrir nada.

### 3. Lectura de los dos a la vez, bloque lleno contra bloque lleno

- Dos buffers de 1 MiB del `ArrayPool` para toda la comparación; nada se asigna por bloque.
- Las dos lecturas van en vuelo al mismo tiempo: un archivo remoto y uno local esperan cada uno solo por sí mismo.
- **Cada bloque se llena antes de comparar.** Se lee hasta tener 1 MiB o llegar al final. Si no, con lecturas cortas
  y desiguales en cada lado, los dos archivos quedarían desalineados.
- Los arreglos del pool pueden ser más largos que lo pedido, así que los dos se cortan al mismo largo.
- Los bloques se comparan con `CommonPrefixLength`, que está vectorizado. La primera diferencia termina la comparación.
- Si un archivo termina antes que el otro (cambió después de leer su tamaño), la diferencia está donde termina el más
  corto.

### 4. En la cola, para el progreso y el botón de cancelar

- `CompareRequest` y `CompareWalker` hacen de la comparación una operación de la cola, como la prueba de archivos
  comprimidos.
- La respuesta va en `OperationReport.Comparison`, que solo usa esta operación y queda nula cuando no hubo respuesta.
- Un archivo que no se puede leer es un error del reporte, con la misma redacción que en cualquier otra operación.

### 5. Qué dos archivos, como en Total Commander

En este orden:

1. Dos archivos marcados en el panel activo.
2. Si no, el archivo del panel activo (el único marcado, o el que está bajo el cursor) contra, en el otro panel:
   - su único archivo marcado;
   - si no, el archivo con el mismo nombre;
   - si no, el archivo bajo el cursor.

Cualquier otra selección (tres marcados en un panel, dos en el otro) se rechaza con un mensaje que explica cómo
elegirlos, sin abrir nada. Las marcas se conservan después de comparar. Las rutas salen de `PanelViewModel.EntryPath`,
así funciona también en una pestaña de resultados (ADR 0060).

### 6. Teclas, botón y respuesta

- **Ctrl+Mayús+D, ⌘⇧D en macOS**, confirmada por el usuario el 2026-12-11. La D es de *diff*, con Mayús junto al Ctrl+D de favoritos. Mayús+F2 queda libre
  para comparar directorios, la tecla de Total Commander para eso.
- Nuevo botón «Comparar» en la barra (`compareContent` en `settings.json`). Como el botón es nuevo, aparece en las
  barras guardadas antes de que existiera (ADR 0044).
- El diálogo muestra las dos rutas y una línea de respuesta:
  - **idénticos**, con el tamaño, en plural CLDR;
  - **tamaños distintos**, con cada tamaño exacto en bytes. Un «1,2 MB» redondeado podría salir igual en los dos;
  - **distintos desde la posición N**, contada desde cero, también en hexadecimal (`0x…`), como la muestra un visor
    hexadecimal.

## Medición

`--only Compare1GB`: el motor contra `cmp` con dos archivos iguales de 1 GB. Mide el mejor caso, con los dos archivos
en la caché de páginas. Es informativa, sin presupuesto; falla solo si alguno de los dos responde mal.

| Máquina | Motor | `cmp` | Motor / `cmp` |
|---|---|---|---|
| Apple M4 Pro, macOS 27.2.1, APFS | 145–147 ms (7,3–7,4 GB/s) | 1392–1427 ms (0,75–0,77 GB/s) | 9,6–9,9× más rápido |

Los dos archivos se escriben por separado con el mismo generador: una copia en APFS puede ser un clon que comparte
bloques. Son corridas sucesivas, cada una con la mediana de 5 rondas que alternan quién va primero. El `cmp` de macOS compara byte
a byte. El motor compara de a 1 MiB con instrucciones vectoriales, y lo que queda es el costo de copiar desde la caché
de páginas. En Linux y con los archivos fuera de la caché no se midió: ahí manda el disco.

## Consecuencias

- La comparación de directorios por contenido llama a `ContentComparer` para cada par, sin pasar por la cola.
- Comparar respeta el orden de la cola: si hay una copia en curso, espera a que termine.
- `OperationReport` puede llevar una respuesta además de errores. Si una segunda operación necesitara una, se
  revisaría si conviene una union de respuestas.

## Límites conocidos

- Con tamaños distintos no se dice dónde empieza la diferencia.
- Un enlace en un proveedor de solo lectura no se sigue.
- No compara carpetas. Eso es la comparación de directorios (paso 2).
