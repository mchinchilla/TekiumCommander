# 0063 — Comparar directorios: Mayús+F2 marca lo que difiere, Alt+Mayús+F2 también por contenido

**Estado:** aceptada · 2026-12-11 · fuera de los hitos

## Contexto

Es el segundo paso de lo acordado con el usuario (ADR 0062): la comparación binaria, luego la de directorios que marca
las diferencias, luego el visor de diferencias de texto. Se acordó la versión de Total Commander: solo la carpeta
actual de cada panel, sin recorrer subcarpetas y sin copiar nada. La versión recursiva con acciones de copiar o borrar
es la sincronización de carpetas, que `CLAUDE.md` deja fuera del núcleo hasta después de M6.

En Total Commander, Mayús+F2 marca en los dos paneles los archivos que están en un solo lado o que son más nuevos, y
después el usuario copia lo marcado con F5. Lo que hace con los empates de fecha de distinto tamaño se decidió aquí,
sin verificarlo en una instalación.

## Decisión

### 1. La regla de marcado

Para cada archivo que muestran los dos paneles:

| Caso | Se marca |
|---|---|
| Está en un solo lado | ese lado |
| Está en los dos, con fechas que difieren en más de 2 s | el más nuevo, sea cual sea el tamaño |
| Está en los dos, con la misma fecha y distinto tamaño | los dos |
| Está en los dos, con la misma fecha y el mismo tamaño | ninguno |

- **Las carpetas no se marcan ni se emparejan.** Un archivo frente a una carpeta del mismo nombre cuenta como un
  archivo de un solo lado.
- **Las marcas que había se reemplazan** en los dos paneles, como en Total Commander: lo marcado es la respuesta.
- **No se lee ningún archivo** (salvo por contenido, §6). La comparación usa los listados que los paneles ya tienen en
  memoria; no pasa por la cola, no tiene progreso y no deja nada en el historial de deshacer.
- **Si nada difiere, lo dice** («Sin diferencias: N archivos, iguales en las dos carpetas», en plural CLDR); si no, no
  hay diálogo, y el resumen de cada panel cuenta lo marcado.

### 2. Margen de 2 segundos

FAT y zip guardan la hora en pasos de 2 s y SFTP en segundos enteros; APFS, NTFS y ext4 en fracciones. Sin margen,
una copia fiel en un pendrive o en un zip saldría «más nueva» del lado de origen. Dos fechas a 2 s o menos se toman
por iguales (`FolderComparer.ToleranceTicks`).

### 3. Los nombres se emparejan exactos, en forma C de Unicode

- **Ordinal**, como «el del mismo nombre» de comparar por contenido (ADR 0062 §5). El contrato no dice si un proveedor
  distingue mayúsculas, y agregarlo para esto obligaría a una versión 0.19 del contrato de plugins. Ver los límites.
- **Después de llevar los dos nombres a la forma C (NFC).** HFS+ guardaba `año` descompuesto (`n` y una tilde
  combinante); un servidor Linux o un zip lo traen compuesto. Sin esto, los dos saldrían como archivos de un solo lado,
  y F5 crearía en el servidor un duplicado que se ve igual. No se pudo comprobar qué forma usa hoy el Finder en APFS
  (crear el archivo desde el Finder pidió un permiso de automatización), así que se normaliza en vez de apostar.
- Un nombre ASCII, o ya en forma C, no se copia: solo se crea una cadena para un nombre que hay que recomponer.

### 4. Solo lo que se ve, y solo una carpeta leída entera

- Compara lo que muestra cada vista: el filtro y el interruptor de ocultos valen, como para toda operación
  (`KeepVisibleMarks`).
- Se rechaza, con un mensaje y sin marcar nada, cuando algún panel:
  - está cargando, o muestra el primer vistazo de solo nombres (ADR 0012), que todavía no tiene tamaños ni fechas;
  - tiene un listado cortado por un error (`PanelPartial`): lo que faltara aparecería como archivos de un solo lado,
    listos para F5 o F8;
  - no pudo leer su carpeta, o muestra resultados de una búsqueda (ADR 0060), que no son una carpeta.
- Se rechaza también con los dos paneles en la misma carpeta.

### 5. Un algoritmo puro en `Core`, sin asignar por archivo

`FolderComparer` ordena por nombre los archivos de cada vista en un arreglo de índices del pool y recorre los dos
a la vez. Devuelve una tabla de marcas por posición de la vista para cada lado y cuántos archivos cayeron en cada caso
(`FolderComparison`). `PanelViewModel.CompareFolders` aplica las marcas. Pruebas primero, en
`FolderComparerTests` (Core) y `CompareFoldersTests` (app).

### 6. Por contenido: Alt+Mayús+F2

Agregado el 2026-12-12, a pedido del usuario. Hace lo mismo que Mayús+F2, con una diferencia: **cada par del mismo
tamaño se lee entero** con `ContentComparer` (ADR 0062) antes de decidir.

- **Idénticos:** no se marcan, aunque las fechas difieran. Es el caso que Mayús+F2 no puede ver: una copia que no
  conservó la fecha.
- **Distintos:** se marcan con la regla de §1, el más nuevo o los dos si tienen la misma fecha.
- **De distinto tamaño, o de un solo lado:** se deciden por el listado, sin leer nada.
- **En la cola**, con progreso y el botón de cancelar: `CompareFoldersRequest` lleva los pares y la suma de sus tamaños,
  y `CompareFoldersWalker` deja una respuesta por par en `OperationReport.Comparisons`.
- **Un par a la vez.** Un servidor o un archivo comprimido atiende una llamada a la vez, y por SFTP cada par cuesta
  varias idas y vueltas; leer varios pares en paralelo queda para cuando se mida que hace falta.
- **Un par que no se puede leer** se informa como error y no se marca: no se sabe nada de él. Los demás sí se marcan.
- **Las marcas se aplican al terminar:**
  - cancelado, no cambia ninguna;
  - las marcas se guardan por nombre (`FolderComparePlan`), porque la vista puede reemplazarse mientras se leen los
    pares;
  - un panel que se fue a otra carpeta mientras tanto conserva las suyas: esos nombres son de la carpeta anterior.
- **La tecla:** Alt, como Alt+Mayús+F9 prueba archivos comprimidos; en macOS, ⌥⇧F2. No se verificó qué hace Total
  Commander con esa combinación; el usuario la confirmó el 2026-12-12.

## Medición

`--only CompareFolders100k`: los 100 000 archivos del directorio de benchmarks contra sí mismos. Todos se emparejan,
así que cada paso compara dos nombres enteros; la vista ya viene ordenada por nombre, así que el orden ordinal parte
de una entrada casi ordenada. Informativa, sin presupuesto.

| Máquina | Media | Memoria |
|---|---|---|
| Apple M4 Pro, macOS 27.2.1 | 29,5 ms | 196 KB (las dos tablas de marcas) |

Casi todo el tiempo es el orden ordinal de cada lado. Sin la forma C medía 25,6 ms.

## Consecuencias

- Mayús+F2 compara el panel izquierdo con el derecho, sea cual sea el activo. F2 solo sigue renombrando (ADR 0053).
- No tiene botón en la barra: una tecla de Total Commander basta por ahora.
- Mayús+F2 no lee nada y no pasa por la cola; Alt+Mayús+F2 sí, solo si hay pares del mismo tamaño.

## Límites conocidos

- **Mayúsculas:** `Readme.md` en APFS y `README.md` por SFTP en Linux no se emparejan; salen como dos archivos de
  un solo lado.
- **Comparar por contenido no normaliza:** su «el del mismo nombre» (ADR 0062 §5) sigue buscando el nombre exacto, así
  que con Ctrl+Mayús+D un `año` descompuesto no encuentra a su gemelo compuesto y toma el archivo del cursor.
- **Zip y la zona horaria:** un zip guarda la hora local sin zona; comparado con el disco en otra zona horaria, la
  diferencia es de horas enteras y el archivo sale más nuevo de un lado. No hay opción para ignorarla.
- **Enlaces simbólicos:** se comparan por la fecha y el tamaño del enlace, no del archivo al que apuntan.
- **Por contenido (§6):** lee todos los pares del mismo tamaño, también los de la misma fecha; en una carpeta grande por
  SFTP eso tarda. No hay una variante que lea solo los de distinta fecha.
- **Subcarpetas:** no se recorren (ver el contexto). Dos carpetas que solo difieren en sus subcarpetas dicen «Sin
  diferencias».
