# 0047 — Empaquetar deja fuera los metadatos de macOS

**Estado:** aceptada · 2026-12-04 · M6 · amplía [ADR 0042](0042-empaquetadores.md)

## Contexto

En macOS, junto a los archivos del usuario aparecen otros que el sistema escribe por su cuenta:

- **`.DS_Store`:** el Finder guarda en cada carpeta cómo se ve (iconos, orden, posición de la ventana).
- **`._nombre` (AppleDouble):** los atributos extendidos y el resource fork de `nombre` cuando el volumen no puede
  guardarlos junto al archivo (FAT, exFAT, SMB).
- **`__MACOSX`:** la carpeta donde la Utilidad de Archivo de macOS mete esos `._` al crear un zip. Aparece en
  cualquier carpeta que salió de descomprimir uno de esos zips.

Dentro de un archivo comprimido no le sirven a nadie, y en Windows o Linux aparecen como basura. El usuario pidió poder
dejarlos fuera al empaquetar, con la opción visible solo en macOS.

## Decisión

### 1. Dos casillas en Configuración, solo en macOS

- La sección **Empaquetar** tiene dos casillas: «Omitir los archivos .DS_Store» y «Omitir las carpetas __MACOSX y los
  archivos ._». Las dos empiezan marcadas, porque es lo que casi siempre se quiere.
- **Fuera de macOS no se muestran y no se aplican**: el empaquetado lleva todo. El valor guardado se conserva igual,
  porque `settings.json` puede viajar entre máquinas.
- En `settings.json` van en `"packing": { "skipDsStore": …, "skipAppleDouble": … }`. Un valor que no es booleano deja
  el predeterminado (marcado), como `updates.check`.

### 2. Qué se reconoce (`PackExclusions`, Core)

- `.DS_Store` solo como archivo. Una carpeta con ese nombre es del usuario.
- `__MACOSX` solo como carpeta; queda fuera con todo su contenido.
- `._` seguido de al menos un carácter, solo como archivo.
- Sin distinguir mayúsculas en `.DS_Store` y `__MACOSX`: los volúmenes de macOS no las distinguen por defecto.
- La comparación es sobre el nombre, sin asignaciones.

### 3. En el recorrido (`PackWalker`)

- `PackRequest` lleva las exclusiones; la app pone las de Configuración al empezar cada empaquetado.
- Lo excluido **no se informa como omitido**, igual que el propio archivo comprimido: el usuario pidió que no entrara.
- Tampoco se cuenta en el total, así que el progreso llega al final.
- Vale también para lo seleccionado directamente. Si solo había metadatos seleccionados, no se crea ningún archivo
  comprimido.
- Desempaquetar, copiar y probar no cambian: esto es solo para empaquetar.

## Alternativas descartadas

- **Una sola casilla para todo:** `.DS_Store` molesta siempre, pero los `._` guardan atributos extendidos que alguien
  puede querer llevar a otro Mac. Por eso van separadas.
- **Máscaras de exclusión editables** (`*.tmp`, `Thumbs.db`): no se pidió y necesita su propio diseño de interfaz.
- **Aplicarlo en todos los sistemas:** un `.DS_Store` copiado a Linux es raro, y el usuario pidió la opción solo en
  macOS.

## Pruebas

- **Core (TDD):** qué nombres y tipos se excluyen con cada opción, lo que nunca se excluye (`._` solo, `__MACOSX`
  como archivo, `a.DS_Store`), y la lectura y escritura de `settings.json` con sus valores por defecto.
- **Motor (`PackTests`):** en zip y tar.gz los metadatos quedan fuera sin aviso, el progreso llega al total, y lo
  desempaquetado tiene solo los archivos del usuario; sin exclusiones entran; con solo metadatos seleccionados no se
  crea nada.
- **App:** la elección se guarda y se lee la próxima vez; donde no se ofrece no se aplica; la sección se ve solo en
  macOS.
