# 0019 — Proveedor TAR: solo `.tar` sin comprimir, lector de cabeceras propio

**Estado:** aceptada · 2026-12-02 · M4, paso 6 · enmendada por [ADR 0042](0042-empaquetadores.md): `.tar.gz` y `.tgz`
se leen con un descompresor que avanza en orden y se reutiliza entre entradas

## Contexto

M4 pide archivos ZIP y TAR. El proveedor ZIP (ADR 0017) dejaba el árbol, la caché por sello y listar/stat/abrir
escritos para el zip, aunque no dependen del formato. Un tar no tiene directorio central: para saber qué contiene hay
que recorrer todas sus cabeceras. La mayoría de los tar que circulan están comprimidos (`.tar.gz`, `.tgz`), y gzip no
permite acceso aleatorio.

## Decisión

- **Árbol común.** Índice, nodo, constructor, nombres seguros, caché por sello y listar/stat/abrir pasan a
  `ArchiveFileSystem<T>`, genérico en los datos que cada formato necesita para leer una entrada. Cada formato aporta
  cómo indexar y cómo abrir una entrada. La extracción fue un commit propio sin cambio de comportamiento, salvo que un
  enlace simbólico se lista pero no se abre para leer (el motor ya lo omitía al copiar).
- **Solo `.tar` sin comprimir en M4.** En un `.tar.gz`, indexar exige descomprimir todo, y cada `OpenReadAsync`
  volvería a descomprimir desde el byte 0. Como el motor abre cada entrada por separado, copiar un árbol hacia afuera
  sería cuadrático. Lo único que lo evita es extraer a un temporal o tener el tar entero en memoria, y las dos cosas
  chocan con las reglas del proyecto. Queda fuera hasta tener un diseño medido (por ejemplo, un lector que avanza en
  orden de archivo para copias completas).
  - *Enmienda (ADR 0042 §4):* ese lector llegó. Un `IRandomAccessReadHandle` descomprime hacia adelante. Los
    descompresores quedan guardados donde terminó la última lectura, así que copiar todo en orden de archivo descomprime
    una vez. Una prueba cuenta los bytes descomprimidos.
- **Lector de cabeceras propio**, no `System.Formats.Tar.TarReader`, que lanza excepciones ante datos dañados (la
  misma razón que con `ZipArchive`). `TarWriter` es el escritor de referencia en las pruebas.
  - Lee cabeceras contiguas en ventanas de 64 KB, no una lectura por cabecera. Después de saltar los datos de una
    entrada lee solo 4 KB: si los archivos no son pequeños, una ventana grande releería sobre todo datos (con 100 000
    archivos de 100 KB serían ~6,4 GB para indexar 51 MB de cabeceras). Revisa la cancelación cada 1 024 cabeceras.
  - Checksum aceptado sin signo o con signo (las dos variantes existen). Si no coincide, el archivo está dañado.
  - Fin: un bloque de ceros o el fin del archivo justo en un límite de bloque. Una cabecera parcial es daño.
  - Números en octal o base 256 (GNU). Negativos y desbordes se rechazan. "Los datos caben antes del final" se
    comprueba por resta, como en zip64.
  - Nombres: ustar `prefix/name`, GNU `L`/`K` y PAX `x` (`path`, `linkpath`, `size`, `mtime` con fracción). Los
    registros PAX se delimitan por su largo, no por NUL: los atributos extendidos binarios (capas de contenedores,
    `tar --xattrs`) llevan NULs en sus valores. Un
    nombre GNU de más de 16 KB no se carga: se salta y su entrada queda fuera. Un registro PAX de más de 1 MB, o mal
    formado, deja el archivo como dañado, porque puede llevar el tamaño que ubica las cabeceras siguientes. Los PAX
    globales (`g`) se validan pero no se aplican.
  - Nombres en UTF-8 cuando son UTF-8 válido, Latin-1 si no; después, las mismas reglas de nombres seguros que zip.
  - Tipos:
    - Archivo (`0`, NUL, `7`), carpeta (`5` o nombre terminado en `/`) y enlace simbólico (`2`, listado y nunca
      seguido ni leído).
    - Un enlace duro (`1`) es un segundo nombre para un archivo anterior, con sus datos. Si el destino no existe,
      queda fuera.
    - Dispositivos, FIFOs, etiquetas de volumen y continuaciones quedan fuera y se cuentan.
    - Un archivo disperso (GNU `S` o PAX `GNU.sparse.*`) se lista con su tamaño real, pero abrirlo es `Unsupported`:
      nunca se entregan bytes equivocados.
  - **Entre dos entradas con el mismo nombre gana la última**: así se actualiza un tar (`tar -r`). En zip sigue
    ganando la primera.
- **Contenido**: un rango contiguo tras la cabecera. Tar no guarda checksum del contenido, así que solo se detecta un
  archivo que termina antes de tiempo (`Damaged`).

## Medidas

macOS, Apple Silicon, publicación R2R, cinco corridas, archivos recién creados (en la caché de páginas: el mejor caso).

| Escenario | Medido |
|---|---|
| Enter sobre un `.tar` de 1 000 entradas (1 MB) → frame | primera 31–36 ms; de nuevo 13–14 ms |
| Enter sobre un `.tar` de 100 000 entradas vacías (51 MB, todo cabeceras) → frame | primera 139–149 ms; de nuevo 29–37 ms |
| Enter sobre un `.tar` de 1 000 archivos de 100 KB (103 MB) → frame | primera 35–42 ms; de nuevo 21–30 ms |

La primera entrada a un tar de 100 000 entradas lee sus 51 MB de cabeceras y cabe en el presupuesto de navegación
(< 200 ms). Con archivos que no son pequeños se lee poco más que las cabeceras: unos 4 KB por entrada. Una prueba lo
acota contando los bytes pedidos (200 archivos de 100 KB: menos de 8 KB por cabecera; antes del arreglo, 13 MB).

## Consecuencias

- 30 casos de prueba del proveedor:
  - lo que `TarWriter` escribe en v7, ustar, PAX y GNU, y nombres largos en los tres últimos;
  - con un escritor byte a byte (`RawTar`): checksum con signo, enlaces duros y simbólicos, duplicados, dispositivos,
    nombres inseguros, archivos dispersos, PAX que cambia nombre y hora, PAX con valores binarios, un `K` demasiado
    largo seguido de un `L`, y ocho formas de daño;
  - los bytes que pide indexar un tar de archivos medianos;
  - un archivo truncado bajo un lector abierto;
  - daño aleatorio con 300 semillas fijas sin ninguna excepción.
- Verificado que cada guarda (checksum, límite de tamaño, negativos, tope de nombre largo, tope de PAX, gana la
  última, disperso, lectura corta, cabecera parcial, PAX mal formado, dispositivos, ventana tras un salto, nombre
  demasiado largo que no se olvida, PAX con NUL) hace fallar su prueba al quitarla.
  El tope del nombre largo se prueba por memoria: un registro `L` de 32 MB no se carga.
- El motor copia una carpeta de un `.tar` al disco con contenido y horas. En la ventana, Enter entra a un `.tar`.
- Pendiente en M4: la descarga del plugin tras uso real (un panel entró y salió, se copió algo), que es la aceptación
  del hito.
