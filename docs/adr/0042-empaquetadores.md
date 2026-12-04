# 0042 — Empaquetadores: Alt+F5, Alt+F9 y Alt+Shift+F9 con zip, tar y tar.gz

**Estado:** aceptada · 2026-12-04 · M6 · enmienda [ADR 0019](0019-proveedor-tar.md)

## Contexto

El usuario pidió los empaquetadores de Total Commander, con el mismo planteamiento que los visores:

- el plugin hace el trabajo del formato;
- la app pone la interfaz y la operación.

Las tres órdenes son:

- **Alt+F5:** empaquetar la selección en un archivo comprimido.
- **Alt+F9:** desempaquetar los archivos seleccionados.
- **Alt+Shift+F9:** probarlos.

Los formatos pedidos son zip, rar, tar, bzip y 7zip. Se hace en dos pasos:

1. **Este:** zip, tar y tar.gz, con lo que trae .NET más código propio.
2. **El siguiente:** los demás formatos, con SharpCompress y su propio ADR.
   - RAR y 7z serán solo de lectura: la licencia de RAR prohíbe crearlo, y SharpCompress 1.0 no escribe 7z.

Hasta ahora el plugin de archivos comprimidos solo leía `.zip` y `.tar`. El `.tar.gz` había quedado fuera (ADR 0019)
porque cada entrada se descomprimía desde el principio.

## Decisión

### 1. Contrato 0.14: el plugin escribe el formato y la app recorre

- **`IArchivePacker`** se registra con `registry.AddPacker`.
  - Tiene un sufijo (`.zip`, `.tar.gz`) y un nombre de formato que no se traduce (ZIP, TAR.GZ).
  - `Create(IWriteHandle)` devuelve un `IArchiveWriter`.
  - Hay un empaquetador por sufijo; el segundo recibe `SuffixTaken`.
  - Al descargar el módulo, el catálogo lo quita.
- **`IArchiveWriter`** escribe entrada por entrada, en el orden en que la app recorre:
  - `AddDirectoryAsync` agrega una carpeta, para que también queden las vacías.
  - `AddFileAsync` recibe un `IReadHandle` que debe tener exactamente `PackEntry.Size` bytes, porque tar escribe el
    tamaño antes de los datos.
  - `FinishAsync` escribe el final del archivo.
  - Cada paso devuelve la union **`PackResult`**:
    - `Packed`;
    - `ContentNotRead`: falló la lectura del archivo de origen;
    - `OutputNotWritten`: falló la escritura del archivo comprimido;
    - `ContentChanged`: el archivo creció o se achicó mientras se empaquetaba;
    - `Cancelled`.
- **`PackEntry`** lleva el nombre con `/`, el tamaño, la fecha y los permisos Unix si los hay.
- **Las adaptaciones a `Stream` quedan dentro del plugin**, con sus excepciones, porque `ZipArchive` y `GZipStream`
  hablan `Stream`.
  - Cada adaptador lanza una excepción interna y el escritor la convierte de vuelta en su resultado (invariante 3).
  - Una escritura o lectura síncrona lanza: es un bug, y las pruebas lo detectarían.
- **`PackWalker`** (Operations) es el recorrido:
  - Escribe el archivo con un nombre temporal en la carpeta de destino y lo renombra al final, como la copia. Nunca
    queda un archivo a medio escribir con su nombre real.
  - Va de un archivo a la vez, porque un archivo comprimido es un solo flujo.
  - **Abre cada archivo antes de escribir su cabecera.**
    - Si no se puede abrir, se informa, queda fuera y el archivo comprimido sigue.
    - Si falla a mitad de lectura o cambia de tamaño, el archivo comprimido se abandona y se borra el temporal. Ya no
      hay forma de sacar la entrada.
  - Lee el estado de cada archivo para tener sus permisos: así el bit de ejecución llega al tar.
  - Los enlaces todavía no se empaquetan; se informan como omitidos.
  - Si el destino queda dentro de una carpeta que se está empaquetando, el propio archivo comprimido, su temporal y el
    que va a reemplazar quedan fuera sin aviso, porque no son archivos del usuario.
    - Se reconocen por identidad, no solo por ruta: en macOS y Windows la misma ruta puede escribirse con otras
      mayúsculas.
  - Si el destino ya existe, pregunta como un conflicto. Reemplazarlo se informa como no deshacible. Si es nuevo,
    deshacer lo borra (`UndoCreatedFile`).

### 2. Desempaquetar es una copia

- **`UnpackRequest`** resuelve, para cada archivo, la raíz dentro de él (`zip:///`, `targz:///`) y se la pasa al motor
  de copia de siempre:
  - con su temporal y su renombrado;
  - con sus conflictos y su deshacer;
  - con el paralelismo que permite el proveedor.
- **La copia acepta un nombre por origen.**
  - Con «una carpeta por archivo», la raíz entra con el nombre del archivo sin su sufijo más largo:
    `backup.tar.gz` → `backup`, mediante `ModuleCatalog.ArchiveStem`.
  - Sin esa opción, los hijos de la raíz van directo al destino.
- **Una entrada `../x` nunca sale del destino.**
  - El índice ya normaliza los nombres (ADR 0017).
  - Una prueba lo confirma de punta a punta con un zip hostil.
- **No hay máscara** («desempaquetar solo `*.txt`»): marcar dentro del archivo y pulsar F5 hace lo mismo.

### 3. Escritores

- **ZIP con `ZipArchive.CreateAsync`** sobre un flujo que no permite moverse.
  - Los tamaños van después de los datos (descriptor de datos), con zip64 cuando hace falta, sin guardar nada en
    memoria. Se probó con una entrada de 4,6 GB.
  - Los permisos Unix van en la mitad alta de los atributos externos, como en Info-ZIP.
  - Zip guarda la hora local entre 1980 y 2107. Fuera de ese rango, medido en hora local, la entrada va sin fecha en
    lugar de fallar.
  - Una carpeta se abre y se cierra explícitamente. Si no, al crear la entrada siguiente .NET la terminaba con una
    escritura síncrona.
- **TAR con escritor propio**, ustar más PAX.
  - Un registro PAX `path` cuando el nombre no es ASCII o pasa de 100 bytes.
  - Un registro PAX `size` desde 8 GiB.
  - Al leer un `.tar.gz` el largo todavía no se conoce. Por eso un tamaño de más de 1 EiB se rechaza como daño: su
    final desbordaría.
  - `System.Formats.Tar.TarWriter` no sirve: rechaza escribir un origen que no permite moverse en un archivo que
    tampoco lo permite, que es justo el caso de empaquetar hacia un servidor.
- **TAR.GZ** es el mismo escritor tar pasado por `GZipStream`.

### 4. Leer `.tar.gz` y `.tgz` (enmienda ADR 0019 y D31)

- El esquema es `targz`. El lector de cabeceras tar y el lector de entradas no cambian. Trabajan sobre un
  `IRandomAccessReadHandle` que descomprime hacia adelante (`InflatedHandle`):
  - Su largo es desconocido (`long.MaxValue`) hasta llegar al final. El índice aprende el final por una lectura corta.
  - El índice guarda el largo comprimido, que es lo que compara la caché.
- **Indexar descomprime el archivo entero una vez y llega hasta el final**, aunque el tar termina antes. Así gzip
  verifica su CRC y su largo, y un archivo dañado no se indexa como sano.
- **Los descompresores quedan guardados donde terminó la última lectura**, por índice:
  - Hay hasta 4, cada uno con 128 KB de lo último producido.
  - Abrir la entrada siguiente toma el que llega a ella, así que copiar todo en orden de archivo descomprime una
    sola vez.
  - Leer hacia atrás vuelve a empezar desde el principio.
  - Un descompresor guardado no tiene ningún archivo abierto. Cada apertura trae su handle y se lo presta mientras lee.
  - Un archivo que cambió tiene otro índice, y nunca reutiliza un descompresor viejo.
  - Se liberan al descargar el módulo.
- **El proveedor transfiere un archivo a la vez** (el valor por defecto): dos a la vez descomprimirían cada uno desde
  el principio.

### 5. Probar

- **`TestRequest`** lista cada carpeta y lee cada archivo hasta el final, a través del proveedor del formato.
  - Cada entrada dañada se informa y la prueba sigue.
- Qué se comprueba depende del formato:
  - **zip:** el CRC de cada entrada;
  - **gzip:** el CRC y el largo del flujo;
  - **tar sin comprimir:** solo la estructura, porque no guarda sumas. El resultado lo dice.
- El resultado tiene su propia ventana («Prueba de archivos comprimidos»). Se muestra aunque no falle nada, con cuántos
  archivos se leyeron.

### 6. Teclas y diálogos

- **Alt+F5, Alt+F9 y Alt+Shift+F9**, como en Total Commander. No actúan si el foco está en un cuadro de texto.
- **Empaquetar:**
  - Sugiere la carpeta del otro panel. El nombre es el de lo que se empaqueta, o el de la carpeta de origen si son
    varias cosas, más el sufijo del primer formato.
  - El diálogo tiene una lista de formatos; elegir uno cambia el sufijo del nombre escrito.
  - Un nombre que no termina en un sufijo conocido, una carpeta que no existe o un lugar de solo lectura se señalan en
    el mismo diálogo, antes de hacer nada.
- **Desempaquetar:**
  - Sugiere la carpeta del otro panel, con la casilla «En una carpeta con el nombre de cada archivo comprimido».
  - La casilla empieza marcada, para no esparcir archivos, y se recuerda durante la sesión.
- **Desempaquetar o probar algo que no es un archivo comprimido** lo dice sin preguntar nada.
- Hay 18 claves nuevas en `lang/en.po` y `lang/es.po`. Los nombres de formato no se traducen.

## Alternativas descartadas

- **SharpCompress para todo desde ahora:** zip, tar y gzip ya están en .NET. La dependencia y su revisión (si usa
  reflection en runtime) van en su propio paso.
- **`TarWriter`:** rechaza orígenes que no permiten moverse, como se explicó en el punto 3.
- **Extraer el `.tar.gz` a un temporal para leerlo:** deja datos del usuario en disco y una copia que puede quedar
  desactualizada.

## Pruebas

- **Plugin (`PackerTests`):**
  - Ida y vuelta en los tres formatos, con los lectores del plugin y con los de referencia (`ZipArchive`, `TarReader`):
    - un nombre de más de 100 bytes que no es ASCII;
    - una carpeta vacía;
    - el bit de ejecución;
    - la fecha.
  - Un archivo que no tiene el tamaño declarado falla su paso.
  - Una escritura que falla se informa y no se escribe nada más.
  - Un byte dañado en la cabecera gzip, en los datos o en el CRC, y un archivo truncado, dejan el `.tar.gz` ilegible.
  - Un tamaño hostil cerca de `long.MaxValue` en un `.tar.gz` es daño, no una excepción.
  - Lo que se empaqueta lo leen también las herramientas del sistema: `tar -xf`, `gzip -t`, `unzip -t`. Se comprueban
    contenido, carpeta vacía, fecha y bit de ejecución. Si la herramienta no está instalada, la prueba se omite.
  - El registro PAX `size` de un archivo de 9 GiB, leído con `TarReader`.
  - Fechas en los límites de zip (1970, 1980, 2107).
  - Leer las 40 entradas en orden descomprime como máximo un tar más después de indexar. Leer hacia atrás también da
    los bytes correctos.
- **Catálogo (Core, TDD):**
  - un empaquetador por sufijo;
  - gana el sufijo más largo (`.tar.gz` antes que `.gz`);
  - se quitan al descargar el módulo;
  - el nombre sin sufijo.
- **Motor (`PackTests`):**
  - Empaquetar y desempaquetar en una carpeta propia en los tres formatos, sin que quede el temporal.
  - Desempaquetar directo en el destino.
  - El archivo comprimido nunca se empaqueta a sí mismo ni al que reemplaza, y no se informa como omitido.
  - Un destino existente: omitirlo o reemplazarlo, que se informa como no deshacible.
  - Cancelar a mitad no deja nada, ni en `.tar.gz` ni en zip.
  - Un sufijo sin empaquetador se rechaza.
  - Un zip con `../` no escribe fuera del destino.
  - Probar un archivo sano, uno dañado y algo que no es un archivo comprimido.
- **Plugin cargado (`ArchivesPluginTests`):** después de empaquetar un `.tar.gz` y leerlo de vuelta, el contexto del
  plugin se recolecta al descargarlo.
- **App:**
  - Los diálogos reales: elegir un formato cambia el sufijo, y la casilla de desempaquetar llega en la respuesta.
  - En la ventana:
    - Alt+F5 sugiere `plain.zip` en el otro panel y empaqueta como `.tar.gz` si se escribe ese sufijo;
    - un `.rar` se señala en el diálogo;
    - Alt+F9 desempaqueta en `out/a/`;
    - Alt+Shift+F9 da un archivo sano y uno dañado;
    - con algo que no es un archivo comprimido, lo dice sin preguntar.
- Suite completa: 1568 pruebas, 1559 pasan, 9 omitidas (las mismas que antes de este cambio), 0 fallos.

## Consecuencias

- Algunos escritorios Linux usan Alt+F-teclas para sí mismos (mover o redimensionar ventanas). Ahí los atajos no
  llegan a la app hasta que se liberen en el sistema.
- Las teclas solo se probaron en Avalonia headless, igual que las pestañas.
- Leer un `.tar.gz` en desorden cuesta volver a descomprimir desde el principio. Un panel que abre entradas al azar
  (F3 sobre varios archivos hacia atrás) lo paga.
- La app sabe que el esquema `tar` no guarda sumas, para decirlo al probar. Cuando lleguen más formatos, ese dato
  debería venir del plugin.
- No hay nivel de compresión elegible, cifrado, volúmenes ni «mover al archivo comprimido».
- 7z, RAR, `.tar.bz2`, `.tar.xz`, `.bz2` y `.xz` llegan en el siguiente paso.
