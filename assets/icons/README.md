# Íconos de TekiumCommander

| Archivo | Uso |
|---|---|
| `icon.svg` | Maestro 512×512. Origen de `.icns` (macOS), `.ico` (Windows) e hicolor (Linux), en todos los tamaños |
| `icon-mono.svg` | Monocromo, hereda `currentColor`. Barra de menús de macOS, bandeja, fondos con ruido |
| `logo-horizontal.svg` | README, sitio, pantalla "Acerca de". El texto usa Space Grotesk: convertir a trazados antes de distribuir |

Concepto: dos paneles blancos recortan el fondo y el canal que dejan tiene forma de `>`, el prompt de comando en
espacio negativo. Solo dos formas, sin detalle fino, para que sobreviva al dock y al favicon.

Reglas: el gradiente siempre corre de cian (arriba izquierda) a morado (abajo derecha), nunca rotado ni invertido.
Sobre foto o fondo con ruido, usar `icon-mono.svg`. Aire libre alrededor del lockup: media altura del ícono por lado.

## Generar los formatos por SO

```bash
packaging/icons/render.sh   # solo macOS: PNG con transparencia en png/ y png/macos/, y TekiumCommander.ico
```

Los PNG y el `.ico` se guardan en el repositorio: Linux y Windows se empaquetan sin rasterizador (ADR 0025).
Linux hicolor puede instalar además `icon.svg` en `/usr/share/icons/hicolor/scalable/apps/tekium-commander.svg`.
