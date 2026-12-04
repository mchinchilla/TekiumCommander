# Archivos de prueba

Los `7Zip.*.7z` y `Rar*.rar` vienen de las pruebas de SharpCompress
(<https://github.com/adamhathcock/sharpcompress>, `tests/TestArchives/Archives`), bajo licencia MIT:
ver `SharpCompress-LICENSE.txt`. No hay herramienta libre para crear RAR, así que se usan los suyos.

Hechos para estas pruebas (docs/adr/0043):

- `made.7z`: 7-Zip en Alpine, sólido, con un archivo vacío, un enlace simbólico y permisos Unix (`-snl`).
- `many.7z`: 20 archivos en un solo bloque sólido, para medir que leerlos en orden no decodifica el bloque una vez por archivo.
- `hidden.7z`: 7-Zip en Alpine, con los nombres cifrados (`-mhe=on`).
- `sample.tar.xz`: un tar ustar comprimido con xz.
- `concatenated.tar.bz2`: dos flujos bzip2 seguidos, como los escriben los compresores en paralelo.
