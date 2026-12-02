# Íconos de TekiumCommander

| Archivo | Uso |
|---|---|
| `icon.svg` | Maestro 512×512. Origen de `.icns` (macOS), `.ico` (Windows) e hicolor (Linux) |
| `icon-small.svg` | 16–24 px. El canal en `>` se endereza a dos barras para que no se empaste |
| `icon-mono.svg` | Monocromo, hereda `currentColor`. Barra de menús de macOS, bandeja, fondos con ruido |
| `logo-horizontal.svg` | README, sitio, pantalla "Acerca de". El texto usa Space Grotesk: convertir a trazados antes de distribuir |

Concepto: dos paneles blancos recortan el fondo y el canal que dejan tiene forma de `>`, el prompt de comando en
espacio negativo. Solo dos formas, sin detalle fino, para que sobreviva al dock y al favicon.

Reglas: el gradiente siempre corre de cian (arriba izquierda) a morado (abajo derecha), nunca rotado ni invertido.
Sobre foto o fondo con ruido, usar `icon-mono.svg`. Aire libre alrededor del lockup: media altura del ícono por lado.

## Generar los formatos por SO

```bash
# macOS .icns
mkdir -p TekiumCommander.iconset
for s in 16 32 64 128 256 512 1024; do
  rsvg-convert -w $s -h $s icon.svg -o TekiumCommander.iconset/icon_${s}x${s}.png
done
iconutil -c icns TekiumCommander.iconset

# Windows .ico (16 y 24 desde la variante pequeña)
rsvg-convert -w 16  -h 16  icon-small.svg -o i16.png
rsvg-convert -w 24  -h 24  icon-small.svg -o i24.png
for s in 32 48 64 128 256; do rsvg-convert -w $s -h $s icon.svg -o i${s}.png; done
magick i16.png i24.png i32.png i48.png i64.png i128.png i256.png TekiumCommander.ico

# Linux hicolor: instalar icon.svg en
#   /usr/share/icons/hicolor/scalable/apps/tekium-commander.svg
```
