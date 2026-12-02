# 0017 — Proveedor ZIP de solo lectura

**Estado:** aceptada · 2026-12-02 · tercer paso de M4

## Contexto

Con el contrato 0.4 (ADR 0016) falta el proveedor que lea un `.zip`. `System.IO.Compression.ZipArchive` existe, pero
informa un archivo dañado lanzando excepciones (invariante 3) y crea un objeto por entrada al abrirlo (invariante 4,
listado). Un gestor de archivos abre zips de terceros: dañados, con nombres hostiles, bombas de compresión.

## Decisión

- **Plugin `Tekium.Commander.Plugin.Archives`** en `plugins/`, que referencia solo el contrato. Registra el esquema
  `zip` y el sufijo `.zip`. Solo lectura: `Capabilities.None`, sin `IWritableFileSystemProvider`.
- **Lector propio del directorio central** (APPNOTE 6.3): registro final, zip64 (localizador, registro final y campo
  extra 0x0001), datos antepuestos (autoextraíbles: todos los desplazamientos corridos lo mismo), nombres UTF-8 con la
  bandera 11 o CP437 sin ella, campo Unicode de Info-ZIP (0x7075) cuando su CRC coincide, horas de NTFS (0x000A) o
  Unix (0x5455) antes que la hora MS-DOS (local, 2 s); una entrada sin hora válida toma la del archivo, para no
  mostrarse ni copiarse como año 1. Varias partes: `Unsupported`. Directorio central > 1 GiB: `Unsupported`. Cualquier
  cosa que no cuadre: `Unreadable(Damaged)`, nunca una excepción. En particular, cada entrada debe empezar y terminar
  antes del directorio central, comparado por resta para que un campo de 64 bits hostil no desborde la comprobación.
- **Índice**: los nombres en un solo búfer UTF-8 y los hijos de cada carpeta contiguos (orden por conteo). Listar una
  carpeta pasa los bytes al `DirectoryListingBuilder` sin asignar por entrada (prueba: 20 000 entradas, menos de
  8 bytes por entrada). Construirlo sí asigna por entrada, una vez por versión del archivo. Los nodos se buscan por
  (carpeta, nombre), no por ruta completa: así el índice ocupa lo que el archivo y no profundidad × largo (un nombre
  de 64 KB "a/a/a/..." retendría ~2 GB con rutas completas). Nombres de más de 4096 caracteres se rechazan.
- **Nombres**: se rechazan (no se muestran) los absolutos, con unidad (`C:`), con segmentos `.` o `..` y con caracteres
  de control: copiados afuera podrían caer fuera del destino ("zip slip"). La barra invertida cuenta como separador;
  segmentos vacíos se colapsan. Ante dos entradas con el mismo nombre, o un archivo donde otra entrada quiere una
  carpeta, gana la primera. Los permisos de archivos hechos en Unix pasan sin setuid, setgid ni sticky.
- **Contenido**: almacenado o deflate. Al final, tamaño y CRC-32 deben coincidir con el directorio central (`Damaged`
  si no). Una entrada que se infla más allá de su tamaño declarado se corta ahí: nunca entrega más bytes que los
  declarados (una bomba no llena el disco). Cifrado (bandera 0 o método 99): `Encrypted`; otro método: `Unsupported`.
  CRC-32 con la instrucción ARM cuando existe (mismo polinomio); tabla si no.
- **El único `catch`**: `InvalidDataException` de `DeflateStream`, su única forma de decir "datos dañados". Si antes
  falló la lectura del archivo contenedor, gana ese resultado.
- **Vigencia**: cada llamada hace `stat` del archivo contenedor; el índice se reutiliza solo si tamaño, hora e
  identidad son los mismos (hasta 8 archivos en memoria). Un archivo reemplazado se vuelve a leer; uno que ya no está
  es `NotFound`.
- **Contenedor**: se lee con el proveedor que lo tenga, resuelto en cada llamada (ADR 0016). El manejador abierto para
  leer una entrada pertenece al lector de esa entrada y se cierra con él.
- El módulo registra `.zip` solo si el esquema `zip` quedó suyo: si no, otro proveedor recibiría sus archivos.

## Consecuencias

- Pruebas con `ZipArchive` como escritor de referencia y un escritor byte a byte para lo que `ZipArchive` no produce
  (zip64, CP437, cifrado, tamaños, desplazamientos y CRC falsos). Daño aleatorio con semillas fijas (300 por archivo,
  clásico y zip64): listar, `stat` y leer todo nunca lanza. Verificado que cada guarda (segmentos `..`, rutas
  absolutas, CRC, bomba, vigencia, corrimiento, límites de desplazamiento y tamaño, largo de nombre) hace fallar su
  prueba al quitarla. Las dos rutas del CRC se prueban contra el valor de control estándar en cualquier máquina.
- El plugin real se carga desde su carpeta con `PluginHost`, lee una entrada comprimida por el catálogo, se descarga y
  su contexto se recolecta (verificado en rojo reteniendo el proveedor). El motor copia una carpeta del zip al disco
  con contenido y horas, y rechaza copiar dentro del zip (`NotWritable`).
- En el panel: Enter sobre un archivo cuyo nombre coincide con un formato registrado entra a él (solo el nombre:
  ningún código de plugin corre por los demás archivos); Backspace en su raíz vuelve a la carpeta con el cursor sobre
  el archivo. Dentro de una ubicación sin escritura, F7, F8 y Shift+F8 avisan antes de preguntar nada; F6 avisa que hay
  que copiar en lugar de mover; un destino de F5/F6 de solo lectura es un problema en el mismo diálogo, no un fallo
  después. Probado sobre la ventana real con el disco y el módulo real; cada guarda verificada en rojo al quitarla.
- Límites de M4: las entradas rechazadas no se informan en la interfaz (el índice las cuenta); un zip64 *con* datos
  antepuestos no se lee; no se mide aún listar un zip de 100 000 entradas ni la primera entrada a un zip (paso 6).
