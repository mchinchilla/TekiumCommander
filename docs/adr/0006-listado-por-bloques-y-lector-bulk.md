# 0006 — `FileEntry` sin nombre, listado por bloques en UTF-8, y `getattrlistbulk` en macOS

**Estado:** aceptada · 2026-12-01 · cambia el contrato de `PLAN.md` §2

## Contexto
Presupuestos de §4: listar 100 000 entradas en menos de 200 ms y con menos de 8 MB asignados. Medido en macOS (APFS),
100 000 archivos con nombres de 26 caracteres de media, proceso nuevo por medición:

| Variante | Tiempo | Asignado |
|---|---|---|
| `FileSystemEnumerator`, solo nombres | 66 ms | 0 MB |
| `FileSystemEnumerator` + metadatos, `string` por entrada | 273 ms | 15,4 MB |
| `FileSystemEnumerator` + metadatos, nombres empaquetados (arreglos que se duplican) | 268 ms | 23,9 MB en frío, 0 en caliente |
| `getattrlistbulk` + metadatos | 110 ms | ~0 |

Conclusiones: el piso del enumerador en macOS es un `stat` por entrada (~165 ms de los 230); ningún diseño de
`FileEntry` lo arregla. Y un `string` por nombre revienta el presupuesto de asignación por sí solo.

## Decisión
1. **`FileEntry` no contiene el nombre**: `readonly record struct` de 24 bytes sin referencias (tamaño, mtime, tipo,
   atributos y la posición del nombre). Solo se crea a través de `DirectoryListingBuilder`.
2. **`DirectoryListing`** guarda entradas y nombres en **bloques de tamaño fijo del `ArrayPool`** (4 096 entradas;
   64 KiB de nombres) que nunca se copian al crecer. Los nombres van en **UTF-8**: la codificación nativa de macOS y
   Linux (sin transcodificar) y la mitad de bytes que UTF-16 para nombres latinos.
3. **Propiedad**: quien recibe `Listed`/`Incomplete` es dueño del listado y lo desecha. El panel reemplaza su fuente de
   ítems *antes* de desechar el anterior, y cada fila copia lo que muestra al crearse.
4. **macOS usa `getattrlistbulk(2)`** por `LibraryImport`: nombre, tipo, mtime, permisos, flags y tamaño de un lote de
   entradas por syscall. Linux y Windows usan `FileSystemEnumerator` (en Windows los metadatos vienen gratis con la
   enumeración). En volúmenes sin soporte (`ENOTSUP`) macOS cae al enumerador.
5. Seguir un enlace simbólico para saber si apunta a un directorio cuesta un `openat` por enlace (raro, sin asignar).

## Resultados (Apple Silicon, APFS, R2R composite)
- Listado de 100 000 entradas por el puerto: **94 ms** (BenchmarkDotNet), 2,5 KB asignados en caliente;
  **5,17 MB en frío** (proceso nuevo, pools vacíos).
- Navegar al directorio hasta el frame que lo muestra: **~160 ms**; se realizan 34 filas de 100 000.
- Arranque hasta el primer frame con filas: **~365 ms** con caché del SO caliente; **1 086 ms** la primera ejecución
  tras publicar (binario no cargado en memoria).

## Consecuencias
- `CopyOutcome.Conflict(FileEntry, FileEntry)` del plan ya no sirve tal cual: en M3 los conflictos llevarán una
  instantánea autocontenida (nombre, tamaño, mtime).
- `IFileIndex.SearchAsync` devuelve `VfsPath`, no `FileEntry`.
- Linux paga un `stat` por entrada: su presupuesto se verá en CI; si no alcanza, `statx` en paralelo.
- Riesgo observado una vez: un listado del home tardó 4,7 s en frío y no se pudo reproducir (después, 4 ms). La
  hipótesis es el `openat` sobre enlaces a OneDrive (File Provider). Si reaparece, cambiar `openat` por `fstatat`.
